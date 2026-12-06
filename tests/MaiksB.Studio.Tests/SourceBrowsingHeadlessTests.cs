using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.ComponentModel;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class SourceBrowsingHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task ReopenedWorkspaceListsAndOpensOnlySelectedDocumentWithoutIndexing()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspacePath = Path.Combine(root.Path, "workspace");
        var sourcePath = Path.Combine(root.Path, "approved-source");
        Directory.CreateDirectory(workspacePath);
        Directory.CreateDirectory(sourcePath);
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "chosen.md"), "chosen visible preview");
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "other.md"), "other not opened");

        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspacePath, CancellationToken.None);
        var grant = new SourceGrant(WorkspaceId.Create().Value, sourcePath, true);
        var initial = await WorkspaceStore.OpenAsync(workspacePath, identity.Id);
        await ((ISourceGrantStore)initial).GrantSourceAsync(identity.Id.Value, grant.SourceId, grant.Root, CancellationToken.None);

        // A fresh window and session reopen the persisted grant; this path performs no import or reindex.
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(workspacePath);

        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        Assert.Same(modules.SourceManager.Sources, sourceList.ItemsSource);
        var listLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnDocumentChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DocumentViewModel.DocumentCandidates) && modules.Document.DocumentCandidates.Count == 2)
                listLoaded.TrySetResult();
        }
        modules.Document.PropertyChanged += OnDocumentChanged;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await listLoaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        modules.Document.PropertyChanged -= OnDocumentChanged;
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var documentList = documentView.FindControl<ListBox>("SourceDocumentList")!;
        Assert.Same(modules.Document.DocumentCandidates, documentList.ItemsSource);
        var candidate = modules.Document.DocumentCandidates.Single(item => item.RelativePath == "chosen.md");
        documentList.SelectedItem = candidate;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var openButton = documentView.FindControl<Button>("OpenDocumentButton")!;
        Assert.Same(modules.Document.OpenDocumentCommand, openButton.Command);
        Assert.True(openButton.Command!.CanExecute(candidate));
        await ((ReactiveCommand<MarkdownDocumentCandidate, System.Reactive.Unit>)openButton.Command).Execute(candidate)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("chosen visible preview", modules.Document.SelectedDocument?.Content);
        Assert.Equal("chosen.md", modules.Document.SelectedDocument?.RelativePath);
        Assert.Empty(modules.Search.Results);
        var reopenedOwner = modules.Workspace.Presentation.CaptureOwner();
        Assert.NotNull(reopenedOwner.Session);
        Assert.Empty(await reopenedOwner.Session!.GetIndexedSourceIdsAsync(reopenedOwner.Session.Id));
        Assert.Equal(grant, Assert.Single(await reopenedOwner.Session.GetSourceGrantsAsync(reopenedOwner.Session.Id, CancellationToken.None)));
        var openedDocument = modules.Document.SelectedDocument;
        await modules.SourceManager.ReindexCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(openedDocument, modules.Document.SelectedDocument);
        Assert.Equal("chosen visible preview", modules.Document.SelectedDocument?.Content);

        File.Delete(Path.Combine(sourcePath, "chosen.md"));
        File.Delete(Path.Combine(sourcePath, "other.md"));
        var emptyStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnBrowseChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DocumentViewModel.BrowseStatus) && modules.Document.BrowseStatus == modules.Workspace.Copy.BrowseEmpty)
                emptyStatus.TrySetResult();
        }
        modules.Document.PropertyChanged += OnBrowseChanged;
        await modules.Document.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
        await emptyStatus.Task.WaitAsync(TimeSpan.FromSeconds(5));
        modules.Document.PropertyChanged -= OnBrowseChanged;
        var browseStatusText = documentView.FindControl<TextBlock>("BrowseStatus")!;
        Assert.Equal(modules.Workspace.Copy.BrowseEmpty, browseStatusText.Text);
        var operationAdmissions = 0;
        using var operationObserver = modules.Workspace.Operations.WhenAnyValue(owner => owner.IsBusy)
            .Subscribe(isBusy => { if (isBusy) operationAdmissions++; });
        var parent = Assert.IsAssignableFrom<Panel>(documentView.Parent);
        var index = parent.Children.IndexOf(documentView);
        var activationCount = 0;
        using var activation = modules.Document.Activator.Activated.Subscribe(_ => activationCount++);
        parent.Children.Remove(documentView);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.English;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        parent.Children.Insert(index, documentView);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.True(activationCount > 0);
        Assert.Equal("This source contains no supported Markdown documents.", browseStatusText.Text);
        Assert.Equal(0, operationAdmissions);
        modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal("Diese Quelle enthält keine passenden Markdown-Dokumente.", browseStatusText.Text);
        Assert.Equal(0, operationAdmissions);
        window.Close();
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task AtoBtoAAndLateNoncooperativeOpenCannotReplaceTheCurrentSource()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspacePath = Path.Combine(root.Path, "workspace");
        var sourceAPath = Path.Combine(root.Path, "source-a");
        var sourceBPath = Path.Combine(root.Path, "source-b");
        Directory.CreateDirectory(workspacePath);
        Directory.CreateDirectory(sourceAPath);
        Directory.CreateDirectory(sourceBPath);
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspacePath, CancellationToken.None);
        var grantA = new SourceGrant(WorkspaceId.Create().Value, sourceAPath, true);
        var grantB = new SourceGrant(WorkspaceId.Create().Value, sourceBPath, true);
        var session = await WorkspaceStore.OpenAsync(workspacePath, identity.Id);
        await ((ISourceGrantStore)session).GrantSourceAsync(session.Id, grantA.SourceId, grantA.Root, CancellationToken.None);
        await ((ISourceGrantStore)session).GrantSourceAsync(session.Id, grantB.SourceId, grantB.Root, CancellationToken.None);
        var browser = new ControlledBrowser(sourceAPath, sourceBPath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(workspacePath);
        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        var aStarted = browser.FirstAListStarted.Task;
        var waitForB = WaitForCandidateAsync(modules.Document, "b.md");
        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantA.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await aStarted.WaitAsync(TimeSpan.FromSeconds(5));

        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantB.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        browser.ReleaseFirstAList(new MarkdownDocumentListResult(ScanStatus.Complete,
            [new MarkdownDocumentCandidate("stale-a.md", 7)], SourcePath: sourceAPath));
        await waitForB.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("b.md", Assert.Single(modules.Document.DocumentCandidates).RelativePath);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, modules.Document.BrowseStatus);

        var waitForAAgain = WaitForCandidateAsync(modules.Document, "a-current.md");
        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantA.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await waitForAAgain.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Assert.Equal("a-current.md", Assert.Single(modules.Document.DocumentCandidates).RelativePath);
        Assert.DoesNotContain(modules.Document.DocumentCandidates, item => item.RelativePath == "stale-a.md");

        var candidate = Assert.Single(modules.Document.DocumentCandidates);
        var documentList = window.FindControl<DocumentView>("DocumentView")!.FindControl<ListBox>("SourceDocumentList")!;
        documentList.SelectedItem = candidate;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var open = modules.Document.OpenDocumentCommand.Execute(candidate).ToTask();
        await browser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var nextB = WaitForCandidateAsync(modules.Document, "b.md");
        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantB.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        browser.ReleaseOpen(new MarkdownDocument(candidate.RelativePath, "late stale A payload"));
        await open.WaitAsync(TimeSpan.FromSeconds(5));
        await nextB.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Equal("b.md", Assert.Single(modules.Document.DocumentCandidates).RelativePath);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, modules.Document.BrowseStatus);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        var bCandidate = Assert.Single(modules.Document.DocumentCandidates);
        documentList.SelectedItem = bCandidate;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Document.OpenDocumentCommand.Execute(bCandidate).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("current", modules.Document.SelectedDocument?.Content);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, modules.Document.BrowseStatus);
        window.Close();
        await modules.SourceManager.DisposeWatchersAsync();
    }

    private static Task WaitForCandidateAsync(DocumentViewModel document, string relativePath)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DocumentViewModel.DocumentCandidates) &&
                document.DocumentCandidates.Any(candidate => candidate.RelativePath == relativePath)) ready.TrySetResult();
        }
        document.PropertyChanged += Changed;
        if (document.DocumentCandidates.Any(candidate => candidate.RelativePath == relativePath)) ready.TrySetResult();
        return AwaitAndDetachAsync(document, ready, Changed);
    }

    private static async Task AwaitAndDetachAsync(DocumentViewModel document, TaskCompletionSource ready,
        PropertyChangedEventHandler handler)
    {
        try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { document.PropertyChanged -= handler; }
    }

    private sealed class ControlledBrowser(string sourceA, string sourceB) : IMarkdownSourceBrowser
    {
        private readonly TaskCompletionSource<MarkdownDocumentListResult> _firstA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<MarkdownDocument?> _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _aCalls;
        private int _openCalls;
        public TaskCompletionSource FirstAListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            if (SourcePathRules.SamePath(root, sourceA) && Interlocked.Increment(ref _aCalls) == 1)
            {
                FirstAListStarted.TrySetResult();
                return _firstA.Task; // deliberately ignores cancellation to exercise the VM's generation check
            }
            if (!SourcePathRules.SamePath(root, sourceA) && !SourcePathRules.SamePath(root, sourceB))
                return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Failed, [], "unknown-source", root));
            var path = SourcePathRules.SamePath(root, sourceA) ? "a-current.md" : "b.md";
            var status = path == "b.md" ? ScanStatus.Incomplete : ScanStatus.Complete;
            return Task.FromResult(new MarkdownDocumentListResult(status,
                [new MarkdownDocumentCandidate(path, path.Length)], "file-count-limit", root));
        }
        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            if (SourcePathRules.SamePath(root, sourceA) && Interlocked.Increment(ref _openCalls) == 1)
            {
                OpenStarted.TrySetResult();
                return _open.Task; // noncooperative completion occurs after the source has changed
            }
            return Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, "current"));
        }
        public void ReleaseFirstAList(MarkdownDocumentListResult result) => _firstA.TrySetResult(result);
        public void ReleaseOpen(MarkdownDocument document) => _open.TrySetResult(document);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; }
        public TemporaryDirectory()
        {
            var raw = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(raw);
            Path = ResolveAliases(raw);
        }
        public void Dispose() => Directory.Delete(Path, recursive: true);
        private static string ResolveAliases(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var current = System.IO.Path.GetPathRoot(full)!;
            foreach (var component in System.IO.Path.GetRelativePath(current, full)
                         .Split(new[] { System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, component);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target) current = target.FullName;
            }
            return current;
        }
    }
}
