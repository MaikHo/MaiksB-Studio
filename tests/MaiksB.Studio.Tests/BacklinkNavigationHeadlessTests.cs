using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class BacklinkNavigationHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DisplayedBacklinkButtonOpensThroughSourceBrowser()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            Assert.Equal("origin.md", backlink.RelativePath);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var button = FindBacklinkButton(documentView, modules.Document.BacklinkOpenLabel);
            Assert.Same(modules.Document.OpenBacklinkCommand, button.Command);
            Assert.Same(backlink, button.CommandParameter);

            await ((ReactiveCommand<MarkdownBacklink, Unit>)button.Command!)
                .Execute((MarkdownBacklink)button.CommandParameter!).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("origin.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("[target](target.md)", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ChangedDisplayedBacklinkRevisionIsNotProjected()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var button = FindBacklinkButton(documentView, modules.Document.BacklinkOpenLabel);
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "[target](foobar.md)");

            await ((ReactiveCommand<MarkdownBacklink, Unit>)button.Command!)
                .Execute((MarkdownBacklink)button.CommandParameter!).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("target.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.NotEqual("[target](foobar.md)", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DelayedBacklinkResultAfterWorkspaceSwitchIsDiscarded()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var browser = new DelayedOriginBrowser();
        var (modules, window, _) = await OpenSearchHitAsync(root, browser);
        using var nextWorkspace = new TemporaryDirectory();
        try
        {
            var button = FindBacklinkButton(window.FindControl<DocumentView>("DocumentView")!, modules.Document.BacklinkOpenLabel);
            var opening = ((ReactiveCommand<MarkdownBacklink, Unit>)button.Command!)
                .Execute((MarkdownBacklink)button.CommandParameter!).ToTask();
            await browser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await modules.Workspace.OpenWorkspaceAsync(nextWorkspace.Path);
            Assert.Equal(Path.GetFullPath(nextWorkspace.Path), modules.Workspace.WorkspacePath);
            Assert.Null(modules.Document.SelectedDocument);
            browser.ReleaseOpen.TrySetResult();

            await opening.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(Path.GetFullPath(nextWorkspace.Path), modules.Workspace.WorkspacePath);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Empty(modules.Document.Backlinks);
        }
        finally
        {
            browser.ReleaseOpen.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private static async Task<((DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
        SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) Modules,
        MainWindow Window, string SourcePath)>
        OpenSearchHitAsync(TemporaryDirectory root, IMarkdownSourceBrowser? sourceBrowser = null)
    {
        var workspacePath = Path.Combine(root.Path, "workspace");
        var sourcePath = Path.Combine(root.Path, "source");
        Directory.CreateDirectory(workspacePath);
        Directory.CreateDirectory(sourcePath);
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "[target](target.md)");
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "target.md"), "unique backlink navigation phrase");

        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: sourceBrowser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(workspacePath);
        await modules.SourceManager.ImportFolderAsync(sourcePath);
        modules.Search.SearchQuery = "unique backlink navigation phrase";
        await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        var hit = Assert.Single(modules.Search.Results);
        modules.Search.SelectedHit = hit;
        Assert.True(await modules.Document.OpenSelectedHitAsync(hit));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Single(modules.Document.Backlinks);
        Assert.NotNull(FindBacklinkButton(window.FindControl<DocumentView>("DocumentView")!, modules.Document.BacklinkOpenLabel));
        return (modules, window, sourcePath);
    }

    private static Button FindBacklinkButton(DocumentView documentView, string label) =>
        documentView.GetVisualDescendants().OfType<Button>()
            .Single(button => string.Equals(AutomationProperties.GetName(button), label, StringComparison.Ordinal));

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class DelayedOriginBrowser : IMarkdownSourceBrowser
    {
        private readonly MarkdownSourceScanner _inner = new();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseOpen => _release;

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            _inner.ListAsync(root, cancellationToken);

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            var document = await _inner.OpenAsync(root, candidate, CancellationToken.None);
            if (candidate.RelativePath == "origin.md")
            {
                OpenStarted.TrySetResult();
                await _release.Task;
            }
            return document;
        }
    }
}
