using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive;
using System.ComponentModel;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class SourceBrowsingHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task SourceExplorerCreatesOneFolderAndMarkdownFileOnlyAfterWriteGrant()
    {
        if (!UnixMarkdownTarget.IsSupported) return;
        WorkspaceWindowSmokeTests.SetupHeadless();
        var fixture = EditorTestPaths.CreateDirectory("maiksb-create-shell-");
        var workspace = fixture.CreateSubdirectory("workspace").FullName;
        var source = fixture.CreateSubdirectory("source").FullName;
        await File.WriteAllTextAsync(Path.Combine(source, "first.md"), "# original");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            await modules.SourceManager.ImportFolderAsync(source);
            modules.SourceManager.SelectedSource = Assert.Single(modules.SourceManager.Sources);
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var panel = view.FindControl<Expander>("CreateSourceEntryPanel")!;
            Assert.False(panel.IsVisible);
            await modules.SourceManager.PrepareAccessModeCommand.Execute().ToTask();
            await modules.SourceManager.ConfirmAccessModeCommand.Execute().ToTask();
            await WaitFor(() => panel.IsVisible);
            panel.IsExpanded = true;
            var input = view.FindControl<TextBox>("NewSourceEntryPath")!;
            var folder = view.FindControl<Button>("CreateSourceFolderButton")!;
            var file = view.FindControl<Button>("CreateSourceFileButton")!;
            input.Text = "notes";
            await WaitFor(() => folder.IsEffectivelyEnabled);
            Assert.Same(modules.Browser.CreateFolderCommand, folder.Command);
            await ((ReactiveCommand<Unit, Unit>)folder.Command!).Execute().ToTask();
            await WaitFor(() => Directory.Exists(Path.Combine(source, "notes")) && modules.Browser.EntryCreateStatus.Contains("Angelegt", StringComparison.Ordinal));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(source, "notes")));
            input.Text = "notes/entry.md";
            await WaitFor(() => file.IsEffectivelyEnabled);
            Assert.Same(modules.Browser.CreateFileCommand, file.Command);
            await ((ReactiveCommand<Unit, Unit>)file.Command!).Execute().ToTask();
            await WaitFor(() => modules.Browser.Candidates.Any(c => c.RelativePath == "notes/entry.md"));
            Assert.Empty(await File.ReadAllBytesAsync(Path.Combine(source, "notes/entry.md")));
            Assert.Equal("# original", await File.ReadAllTextAsync(Path.Combine(source, "first.md")));
            input.Text = "first.md";
            await WaitFor(() => file.IsEffectivelyEnabled);
            Assert.Same(modules.Browser.CreateFileCommand, file.Command);
            await ((ReactiveCommand<Unit, Unit>)file.Command!).Execute().ToTask();
            await WaitFor(() => modules.Browser.EntryCreateStatus.Contains("existiert", StringComparison.Ordinal));
            Assert.Equal("# original", await File.ReadAllTextAsync(Path.Combine(source, "first.md")));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            await modules.SourceManager.DisposeWatchersAsync();
            fixture.Delete(true);
        }

        static async Task WaitFor(Func<bool> condition)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!condition()) await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ExplicitTextButtonImportsLiteralContentForOneFolderOnly()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspace = Directory.CreateDirectory(Path.Combine(root.Path, "workspace")).FullName;
        var first = Directory.CreateDirectory(Path.Combine(root.Path, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(root.Path, "second")).FullName;
        const string literal = "**literal** [link](a.md) ![image](https://example.invalid) <tag>";
        await File.WriteAllTextAsync(Path.Combine(first, "example.TXT"), literal);
        await File.WriteAllTextAsync(Path.Combine(second, "ignored.txt"), literal);
        await File.WriteAllTextAsync(Path.Combine(second, "visible.md"), "markdown");
        var modules = WorkspaceViewModelFixture.Create();
        var manager = modules.SourceManager;
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, manager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(workspace);
            var folders = new Queue<string>([first, second]);
            using var picker = manager.PickFolder.RegisterHandler(context =>
                context.SetOutput(new FolderPickerOperation(Task.FromResult<string?>(folders.Dequeue()))));
            var button = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<Button>("ImportTextButton")!;
            Assert.True(button.IsVisible);
            Assert.Same(manager.ImportTextCommand, button.Command);
            await manager.ImportTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SourceFormats.MarkdownAndText, Assert.Single(manager.Sources).Formats);
            var presenter = new MarkdownDocumentPresenter { Document = modules.Document.SelectedDocument };
            Assert.Equal(literal, Assert.IsType<TextBlock>(presenter.Content).Text);
            await manager.ImportSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SourceFormats.Markdown, Assert.Single(manager.Sources, g => g.Root == second).Formats);
            Assert.Equal("visible.md", modules.Document.SelectedDocument?.RelativePath);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await manager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task BrowserProjectsBoundedCandidatesAsFocusableTree()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "tree-source");
        var browser = new TreeProjectionBrowser(setup.SourcePath, 512);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!
                .SelectedItem = Assert.Single(modules.SourceManager.Sources);
            await WaitForCandidateAsync(modules.Browser, "docs/document-0500.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);

            var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var tree = view.FindControl<TreeView>("SourceDocumentList")!;
            Assert.Equal(modules.Browser.TreeRoots, tree.ItemsSource);
            Assert.Equal(modules.Workspace.Copy.BrowseSourcePrefix + "tree-source",
                view.FindControl<TextBlock>("BrowseSourceName")!.Text);
            Assert.False(view.FindControl<TextBlock>("BrowseSourceName")!.Text!.Contains(setup.SourcePath, StringComparison.Ordinal));

            var folder = Assert.Single(modules.Browser.TreeRoots, node => node.Name == "docs");
            Assert.Equal("docs", folder.Name);
            Assert.Null(folder.Candidate);
            Assert.Equal(512, folder.Children.Count);
            Assert.Contains(folder.Children, node => node.RelativePath == "docs/document-0500.md" && node.Length == 500);
            Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, modules.Browser.ListingStatus);
            Assert.True(tree.Focusable);
            Assert.True(tree.IsTabStop);
            tree.SelectedItem = null;
            tree.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Assert.Same(folder, tree.SelectedItem);
            Assert.Same(folder, modules.Browser.SelectedTreeNode);
            Assert.Null(modules.Browser.SelectedCandidate);

            var candidate = modules.Browser.Candidates.Single(item => item.RelativePath == "docs/document-0500.md");
            SelectCandidate(tree, modules.Browser, candidate);
            Assert.Same(candidate, modules.Browser.SelectedCandidate);
            var openButton = view.FindControl<Button>("OpenDocumentButton")!;
            Assert.True(openButton.Command!.CanExecute(candidate));
            await ((ReactiveCommand<MarkdownDocumentCandidate, Unit>)openButton.Command).Execute(candidate)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(candidate.RelativePath, modules.Document.SelectedDocument?.RelativePath);
            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Equal("Source: tree-source", view.FindControl<TextBlock>("BrowseSourceName")!.Text);
            modules.Workspace.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Equal("Quelle: tree-source", view.FindControl<TextBlock>("BrowseSourceName")!.Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task BrowserOpenedDocumentCanBeBookmarkedFromTheRealLocalizedView()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "bookmark-browser-source");
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "browse-bookmark.md"), "synthetic browser bookmark");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Width = 560;
        window.Height = 400;
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
            sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
            await WaitForCandidateAsync(modules.Browser, "browse-bookmark.md");
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var browserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var tree = browserView.FindControl<TreeView>("SourceDocumentList")!;
            var candidate = Assert.Single(modules.Browser.Candidates);
            var openButton = browserView.FindControl<Button>("OpenDocumentButton")!;
            var commandReady = modules.Browser.OpenDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            var buttonReady = WaitForButtonEffectivelyEnabledAsync(openButton);
            SelectCandidate(tree, modules.Browser, candidate);
            Assert.Same(modules.Browser.OpenDocumentCommand, openButton.Command);
            Assert.Same(candidate, openButton.CommandParameter);
            await commandReady.WaitAsync(TimeSpan.FromSeconds(5));
            await buttonReady.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(openButton.Command!.CanExecute(openButton.CommandParameter));
            var openStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var startedSubscription = modules.Browser.OpenDocumentCommand.IsExecuting
                .Where(isExecuting => isExecuting).Take(1).Subscribe(_ => openStarted.TrySetResult());
            var openTask = ((ReactiveCommand<MarkdownDocumentCandidate, Unit>)openButton.Command!)
                .Execute((MarkdownDocumentCandidate)openButton.CommandParameter!).ToTask();
            await openStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await openTask.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForDocumentAsync(modules.Document, "browse-bookmark.md", "synthetic browser bookmark");
            Assert.Equal("synthetic browser bookmark", modules.Document.SelectedDocument?.Content);
            Assert.True(modules.Bookmarks.CanSave);

            var refreshFinished = WaitForCommandIdleAfterBusyAsync(modules.Bookmarks.RefreshCommand.IsExecuting);
            documentView.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var bookmarkView = documentView.FindControl<BookmarkView>("BookmarkView")!;
            var saveButton = bookmarkView.FindControl<Button>("SaveBookmarkButton")!;
            Assert.Same(modules.Bookmarks.SaveCommand, saveButton.Command);
            await refreshFinished.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForButtonEffectivelyEnabledAsync(saveButton).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(saveButton.Command!.CanExecute(saveButton.CommandParameter));
            await ((ReactiveCommand<Unit, Unit>)saveButton.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            var saved = Assert.Single(modules.Bookmarks.Items);
            Assert.Equal("browse-bookmark.md", saved.RelativePath);
            Assert.Same(modules.Bookmarks.Items, bookmarkView.FindControl<ListBox>("BookmarkList")!.ItemsSource);
            Assert.Equal(modules.Bookmarks.Copy.Saved, bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);
            modules.Bookmarks.SelectedBookmark = saved;
            await AssertBookmarkActionsFitAndFollowKeyboardOrderAsync(window, bookmarkView);

            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("Bookmarks", documentView.FindControl<TabItem>("BookmarkTab")?.Header);
            Assert.Equal("Bookmark current document", saveButton.Content);
            await AssertBookmarkActionsFitAndFollowKeyboardOrderAsync(window, bookmarkView);
            modules.Workspace.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("Lesezeichen", documentView.FindControl<TabItem>("BookmarkTab")?.Header);
            Assert.Equal("Aktuelles Dokument merken", saveButton.Content);
            await AssertBookmarkActionsFitAndFollowKeyboardOrderAsync(window, bookmarkView);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task BookmarkTabLoadsPersistedListOnFirstActivationOfANewWorkspaceSession()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var workspacePath = Path.Combine(root.Path, "bookmark-workspace");
        var sourcePath = Path.Combine(root.Path, "bookmark-source");
        var additionalSourcePath = Path.Combine(root.Path, "bookmark-additional-source");
        Directory.CreateDirectory(workspacePath);
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(additionalSourcePath);
        const string content = "persisted synthetic bookmark";
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "saved.md"), content);
        await File.WriteAllTextAsync(Path.Combine(additionalSourcePath, "new.md"), "synthetic import");
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspacePath, CancellationToken.None);
        var grant = new SourceGrant(WorkspaceId.Create().Value, sourcePath, true);
        var storedSession = await WorkspaceStore.OpenAsync(workspacePath, identity.Id);
        await ((ISourceGrantStore)storedSession).GrantSourceAsync(identity.Id.Value, grant.SourceId, grant.Root, CancellationToken.None);
        Assert.True(BookmarkReference.TryCreate(identity.Id, grant.SourceId, "saved.md",
            DocumentRevision.Compute(content), out var reference));
        Assert.Equal(BookmarkSaveStatus.Saved, await storedSession.SaveBookmarkAsync(reference!));

        var listCalls = 0;
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        sessionFactory.ListBookmarks = (session, id, token) =>
        {
            listCalls++;
            return session.ListBookmarksAsync(id, token);
        };
        var modules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var tabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            await modules.Workspace.OpenWorkspaceAsync(workspacePath);
            Assert.Equal(0, listCalls);
            var pickerCalls = 0;
            using var picker = modules.SourceManager.PickFolder.RegisterHandler(context =>
            {
                pickerCalls++;
                context.SetOutput(new FolderPickerOperation(Task.FromResult<string?>(additionalSourcePath)));
            });
            var importButton = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<Button>("ImportButton")!;
            Assert.Same(modules.SourceManager.ImportSourceCommand, importButton.Command);
            Assert.True(importButton.Command!.CanExecute(importButton.CommandParameter));
            await modules.SourceManager.ImportSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, pickerCalls);
            Assert.Equal(0, listCalls);
            var listLoaded = WaitForBookmarkAsync(modules.Bookmarks, "saved.md");
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await listLoaded.WaitAsync(TimeSpan.FromSeconds(10));

            var view = documentView.FindControl<BookmarkView>("BookmarkView")!;
            Assert.Equal(1, listCalls);
            Assert.Same(modules.Bookmarks.Items, view.FindControl<ListBox>("BookmarkList")!.ItemsSource);
            Assert.Equal("saved.md", Assert.Single(modules.Bookmarks.Items).RelativePath);
            Assert.Equal("new.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("synthetic import", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task BookmarkOpenFailureClearsPreviouslyOpenedContentForChangedMissingAndRevokedTargets()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "bookmark-failure-source");
        const string original = "original synthetic bookmark content";
        var documentPath = Path.Combine(setup.SourcePath, "saved.md");
        await File.WriteAllTextAsync(documentPath, original);
        var delayedBrowser = new DelayedMarkdownSourceBrowser(new MarkdownSourceScanner());
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: delayedBrowser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
            sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
            await WaitForCandidateAsync(modules.Browser, "saved.md");
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var browserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var candidate = Assert.Single(modules.Browser.Candidates);
            var openButton = browserView.FindControl<Button>("OpenDocumentButton")!;
            var openReady = modules.Browser.OpenDocumentCommand.CanExecute.FirstAsync(canExecute => canExecute).ToTask();
            var openButtonReady = WaitForButtonEffectivelyEnabledAsync(openButton);
            SelectCandidate(browserView.FindControl<TreeView>("SourceDocumentList")!, modules.Browser, candidate);
            await openReady.WaitAsync(TimeSpan.FromSeconds(5));
            await openButtonReady.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(openButton.Command!.CanExecute(openButton.CommandParameter));
            await ((ReactiveCommand<MarkdownDocumentCandidate, Unit>)openButton.Command)
                .Execute((MarkdownDocumentCandidate)openButton.CommandParameter!).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForDocumentAsync(modules.Document, "saved.md", original);
            Assert.Equal(original, modules.Document.SelectedDocument?.Content);
            Assert.True(modules.Bookmarks.CanSave);

            var refreshFinished = WaitForCommandIdleAfterBusyAsync(modules.Bookmarks.RefreshCommand.IsExecuting);
            var tabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await refreshFinished.WaitAsync(TimeSpan.FromSeconds(5));
            var bookmarkView = documentView.FindControl<BookmarkView>("BookmarkView")!;
            var saveButton = bookmarkView.FindControl<Button>("SaveBookmarkButton")!;
            await WaitForButtonEffectivelyEnabledAsync(saveButton).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(saveButton.Command!.CanExecute(saveButton.CommandParameter));
            await ((ReactiveCommand<Unit, Unit>)saveButton.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            var saved = Assert.Single(modules.Bookmarks.Items);
            modules.Bookmarks.SelectedBookmark = saved;
            var view = bookmarkView;
            var presenter = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
            var openBookmarkButton = view.FindControl<Button>("OpenBookmarkButton")!;

            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            await WaitForDocumentAsync(modules.Document, "saved.md", original);
            Assert.Equal(original, modules.Document.SelectedDocument?.Content);
            AssertBookmarkStatusRemainsVisible(modules, view, tabs, modules.Bookmarks.Copy.Opened,
                BookmarkCopy.For(UiLanguage.English).Opened);

            var savedReference = saved;
            var priorTimestamp = File.GetLastWriteTimeUtc(documentPath);
            var changedTimestamp = priorTimestamp.AddHours(1);
            File.SetLastWriteTimeUtc(documentPath, changedTimestamp);
            Assert.Equal(changedTimestamp, File.GetLastWriteTimeUtc(documentPath));
            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            await WaitForDocumentAsync(modules.Document, "saved.md", original);
            Assert.Equal(original, modules.Document.SelectedDocument?.Content);
            Assert.Equal(modules.Bookmarks.Copy.Opened, view.FindControl<TextBlock>("BookmarkStatus")!.Text);
            Assert.Equal(savedReference, Assert.Single(modules.Bookmarks.Items));

            const string sameLengthChanged = "modified synthetic bookmark content";
            Assert.Equal(original.Length, sameLengthChanged.Length);
            await AssertBookmarkFailureClearedAsync(modules, openBookmarkButton, presenter, modules.Bookmarks.Copy.Changed,
                async () => await File.WriteAllTextAsync(documentPath, sameLengthChanged));
            Assert.Equal(savedReference, Assert.Single(modules.Bookmarks.Items));
            Assert.Equal(DocumentRevision.Compute(original), savedReference.Revision);
            var persisted = Assert.IsAssignableFrom<IWorkspaceSession>(modules.Workspace.Presentation.CaptureOwner().Session);
            var persistedBookmarks = await persisted.ListBookmarksAsync(savedReference.WorkspaceId.Value, CancellationToken.None);
            Assert.Equal(savedReference.Revision, Assert.Single(persistedBookmarks).Revision);
            AssertBookmarkStatusRemainsVisible(modules, view, tabs, modules.Bookmarks.Copy.Changed,
                BookmarkCopy.For(UiLanguage.English).Changed);

            await File.WriteAllTextAsync(documentPath, original);
            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            await WaitForDocumentAsync(modules.Document, "saved.md", original);
            Assert.Equal(original, modules.Document.SelectedDocument?.Content);
            await AssertBookmarkFailureClearedAsync(modules, openBookmarkButton, presenter, modules.Bookmarks.Copy.Missing,
                () => { File.Delete(documentPath); return Task.CompletedTask; });

            await File.WriteAllTextAsync(documentPath, original);
            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            await WaitForDocumentAsync(modules.Document, "saved.md", original);
            Assert.Equal(original, modules.Document.SelectedDocument?.Content);
            var session = Assert.IsAssignableFrom<IWorkspaceSession>(modules.Workspace.Presentation.CaptureOwner().Session);

            // Keep the established pre-open Revoked case distinct from the following mid-read recheck.
            await session.DisableSourceAsync(saved.SourceId);
            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(modules.Bookmarks.Copy.Revoked, view.FindControl<TextBlock>("BookmarkStatus")!.Text);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Null(presenter.Document);
            Assert.DoesNotContain(original, VisibleText(presenter.Content));
            AssertBookmarkStatusLanguagesWithoutOpening(modules, view, modules.Bookmarks.Copy.Revoked,
                BookmarkCopy.For(UiLanguage.English).Revoked, saved);

            await session.GrantSourceAsync(session.Id, saved.SourceId, setup.SourcePath, CancellationToken.None);
            // Regranting out of band must not silently refresh the old host scope.
            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            Assert.Null(modules.Document.SelectedDocument);
            tabs.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await WaitForBookmarkAsync(modules.Bookmarks, "saved.md");
            saved = Assert.Single(modules.Bookmarks.Items);
            Assert.Equal(savedReference, saved);
            modules.Bookmarks.SelectedBookmark = saved;
            session = Assert.IsAssignableFrom<IWorkspaceSession>(modules.Workspace.Presentation.CaptureOwner().Session);
            await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
            await WaitForDocumentAsync(modules.Document, "saved.md", original);

            var openGate = delayedBrowser.BlockNextOpen();
            Task? pendingOpen = null;
            try
            {
                pendingOpen = OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
                await delayedBrowser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await session.DisableSourceAsync(saved.SourceId);
            }
            finally
            {
                openGate.Release();
                if (pendingOpen is not null)
                    await pendingOpen.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(modules.Bookmarks.Copy.NotAuthorized, view.FindControl<TextBlock>("BookmarkStatus")!.Text);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Null(presenter.Document);
            Assert.DoesNotContain(original, VisibleText(presenter.Content));
            AssertBookmarkStatusLanguagesWithoutOpening(modules, view, modules.Bookmarks.Copy.NotAuthorized,
                BookmarkCopy.For(UiLanguage.English).NotAuthorized, saved);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task DelayedBookmarkReadFromPreviousWorkspaceCannotPresentItsDocumentInNewWorkspace()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "delayed-bookmark-old-source");
        const string oldContent = "synthetic delayed bookmark payload from workspace A";
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "saved.md"), oldContent);
        var oldIdentity = await new WorkspaceIdentityResolver().ResolveAsync(setup.WorkspacePath, CancellationToken.None);
        var oldSession = await WorkspaceStore.OpenAsync(setup.WorkspacePath, oldIdentity.Id);
        Assert.True(BookmarkReference.TryCreate(oldIdentity.Id, setup.Grant.SourceId, "saved.md",
            DocumentRevision.Compute(oldContent), out var oldReference));
        Assert.Equal(BookmarkSaveStatus.Saved, await oldSession.SaveBookmarkAsync(oldReference!));

        var workspaceBPath = Path.Combine(root.Path, "workspace-b");
        var sourceBPath = Path.Combine(root.Path, "delayed-bookmark-new-source");
        Directory.CreateDirectory(workspaceBPath);
        Directory.CreateDirectory(sourceBPath);
        const string newContent = "synthetic workspace B document";
        await File.WriteAllTextAsync(Path.Combine(sourceBPath, "saved.md"), newContent);
        var newIdentity = await new WorkspaceIdentityResolver().ResolveAsync(workspaceBPath, CancellationToken.None);
        var newGrant = new SourceGrant(newIdentity.Id.Value, sourceBPath, true);
        var newSession = await WorkspaceStore.OpenAsync(workspaceBPath, newIdentity.Id);
        await ((ISourceGrantStore)newSession).GrantSourceAsync(newIdentity.Id.Value, newGrant.SourceId,
            newGrant.Root, CancellationToken.None);
        Assert.True(BookmarkReference.TryCreate(newIdentity.Id, newGrant.SourceId, "saved.md",
            DocumentRevision.Compute(newContent), out var newReference));
        Assert.Equal(BookmarkSaveStatus.Saved, await newSession.SaveBookmarkAsync(newReference!));

        var delayedBrowser = new DelayedMarkdownSourceBrowser(new MarkdownSourceScanner());
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: delayedBrowser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        string? newWorkspaceStatus = null;
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var tabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await WaitForBookmarkAsync(modules.Bookmarks, "saved.md");
            Assert.Equal(oldReference, Assert.Single(modules.Bookmarks.Items));
            modules.Bookmarks.SelectedBookmark = oldReference;
            var bookmarkView = documentView.FindControl<BookmarkView>("BookmarkView")!;
            var openButton = bookmarkView.FindControl<Button>("OpenBookmarkButton")!;

            var gate = delayedBrowser.BlockNextOpen(TimeSpan.FromSeconds(30));
            var pendingOpen = OpenBookmarkThroughBoundButtonAsync(openButton, modules.Bookmarks);
            try
            {
                await delayedBrowser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Null(modules.Document.SelectedDocument);
                Assert.Null(documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!.Document);

                await modules.Workspace.OpenWorkspaceAsync(workspaceBPath);
                Assert.Equal(Path.GetFullPath(workspaceBPath), modules.Workspace.WorkspacePath);
                Assert.DoesNotContain(modules.SourceManager.Sources, source => source.SourceId == setup.Grant.SourceId);
                Assert.Contains(modules.SourceManager.Sources, source => source.SourceId == newGrant.SourceId);
                Assert.Null(modules.Document.SelectedDocument);
                Assert.Null(documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!.Document);
                Assert.Empty(modules.Bookmarks.Items);
                Assert.Null(modules.Bookmarks.SelectedBookmark);
                newWorkspaceStatus = modules.Bookmarks.Status;
                Assert.Equal(newWorkspaceStatus, bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);
            }
            finally { gate.Release(); }

            await delayedBrowser.OpenFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await pendingOpen.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForBookmarkAsync(modules.Bookmarks, "saved.md");

            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(Path.GetFullPath(workspaceBPath), modules.Workspace.WorkspacePath);
            Assert.Equal(newReference, Assert.Single(modules.Bookmarks.Items));
            Assert.Null(modules.Bookmarks.SelectedBookmark);
            Assert.Equal(newWorkspaceStatus, modules.Bookmarks.Status);
            Assert.Equal(newWorkspaceStatus, bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);
            Assert.Null(modules.Document.SelectedDocument);
            var presenter = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
            Assert.Null(presenter.Document);
            Assert.DoesNotContain(oldContent, VisibleText(presenter.Content));
            Assert.DoesNotContain(oldContent, bookmarkView.FindControl<TextBlock>("BookmarkStatus")!.Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task RejectedBookmarkSaveStatusRemainsTypedAcrossLanguageAndTabActivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "bookmark-save-status-source");
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "saved.md"), "synthetic status document");
        var throwOnSave = true;
        var sessionFactory = WorkspaceViewModelFixture.CreateSessionFactory();
        sessionFactory.SaveBookmark = (session, reference, token) => throwOnSave
            ? Task.FromException<BookmarkSaveStatus>(new InvalidOperationException("synthetic adapter rejection"))
            : session.SaveBookmarkAsync(reference, token);
        var modules = WorkspaceViewModelFixture.Create(sessionFactory: sessionFactory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
            sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
            await WaitForCandidateAsync(modules.Browser, "saved.md");
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var browserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var candidate = Assert.Single(modules.Browser.Candidates);
            var openButton = browserView.FindControl<Button>("OpenDocumentButton")!;
            var openReady = modules.Browser.OpenDocumentCommand.CanExecute.FirstAsync(canExecute => canExecute).ToTask();
            var openButtonReady = WaitForButtonEffectivelyEnabledAsync(openButton);
            SelectCandidate(browserView.FindControl<TreeView>("SourceDocumentList")!, modules.Browser, candidate);
            await openReady.WaitAsync(TimeSpan.FromSeconds(5));
            await openButtonReady.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(openButton.Command!.CanExecute(openButton.CommandParameter));
            await ((ReactiveCommand<MarkdownDocumentCandidate, Unit>)openButton.Command)
                .Execute((MarkdownDocumentCandidate)openButton.CommandParameter!).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForDocumentAsync(modules.Document, "saved.md", "synthetic status document");
            var tabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            var view = documentView.FindControl<BookmarkView>("BookmarkView")!;
            var save = view.FindControl<Button>("SaveBookmarkButton")!;
            var presenter = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
            var refreshFinished = WaitForCommandIdleAfterBusyAsync(modules.Bookmarks.RefreshCommand.IsExecuting);
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await refreshFinished.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForButtonEffectivelyEnabledAsync(save).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(save.Command!.CanExecute(save.CommandParameter));
            await ((ReactiveCommand<Unit, Unit>)save.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForBookmarkStatusAsync(modules.Bookmarks, modules.Bookmarks.Copy.SaveRejected);
            AssertBookmarkStatusRemainsVisible(modules, view, tabs, modules.Bookmarks.Copy.SaveRejected,
                BookmarkCopy.For(UiLanguage.English).SaveRejected);

            throwOnSave = false;
            var session = Assert.IsAssignableFrom<IWorkspaceSession>(modules.Workspace.Presentation.CaptureOwner().Session);
            await session.DisableSourceAsync(setup.Grant.SourceId);
            await modules.Bookmarks.SaveCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitForBookmarkStatusAsync(modules.Bookmarks, modules.Bookmarks.Copy.NotAuthorized);
            AssertBookmarkStatusRemainsVisible(modules, view, tabs, modules.Bookmarks.Copy.NotAuthorized,
                BookmarkCopy.For(UiLanguage.English).NotAuthorized);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Null(presenter.Document);
            Assert.DoesNotContain("synthetic status document", VisibleText(presenter.Content));
            Assert.Same(modules.Bookmarks.SaveCommand, save.Command);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task RelativeLinkButtonOpensResolvedCandidateAndBackRevalidatesOrigin()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "link-source");
        var browser = new RelativeLinkBrowser(setup.SourcePath);
        var documentPublicationGate = new GatedUiDispatcher(new AvaloniaUiDispatcher());
        var candidatePublicationGate = new GatedUiDispatcher(documentPublicationGate);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser, uiDispatcher: candidatePublicationGate);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var workspaceTabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            workspaceTabs.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
            candidatePublicationGate.HoldCandidatePublicationCompletion(modules.Browser, "docs/index.md");
            sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await candidatePublicationGate.PublicationApplied.WaitAsync(TimeSpan.FromSeconds(5));
            var browserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var list = browserView.FindControl<TreeView>("SourceDocumentList")!;
            var openButton = browserView.FindControl<Button>("OpenDocumentButton")!;
            var index = Assert.Single(modules.Browser.Candidates, item => item.RelativePath == "docs/index.md");
            SelectCandidate(list, modules.Browser, index);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Same(modules.Browser.OpenDocumentCommand, openButton.Command);
            Assert.Same(index, openButton.CommandParameter);
            Assert.Same(index, modules.Browser.SelectedCandidate);
            Assert.True(modules.Workspace.Operations.IsBusy);
            Assert.False(openButton.IsEffectivelyEnabled);
            Assert.False(openButton.Command!.CanExecute(openButton.CommandParameter));

            var firstOpenCommandReady = modules.Browser.OpenDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            var firstOpenButtonReady = WaitForButtonEffectivelyEnabledAsync(openButton);
            candidatePublicationGate.ReleasePublication();
            Assert.True(await firstOpenCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            await firstOpenButtonReady.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(modules.Workspace.Operations.IsBusy);
            Assert.True(openButton.Command.CanExecute(openButton.CommandParameter));
            var indexOpened = WaitForDocumentAsync(modules.Document, "docs/index.md", "[Root guide](../guide.md)");
            var firstOpenFinished = WaitForCommandIdleAfterBusyAsync(modules.Browser.OpenDocumentCommand.IsExecuting);
            await ((ReactiveCommand<MarkdownDocumentCandidate, Unit>)openButton.Command!)
                .Execute(Assert.IsType<MarkdownDocumentCandidate>(openButton.CommandParameter)).ToTask()
                .WaitAsync(TimeSpan.FromSeconds(5));
            await indexOpened.WaitAsync(TimeSpan.FromSeconds(5));
            await firstOpenFinished.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new[] { "docs/index.md" }, browser.OpenedPaths);

            var presenter = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
            var selectedIndexDocument = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            await WaitForPresentedDocumentAsync(presenter, selectedIndexDocument).WaitAsync(TimeSpan.FromSeconds(5));
            Layout(window);
            var link = Assert.Single(FindLinkButtons(presenter));
            var proposal = Assert.IsType<MarkdownLinkProposal>(link.CommandParameter);
            Assert.Equal("guide.md", proposal.Candidate.RelativePath);
            Assert.Same(modules.Browser.OpenLinkedDocumentCommand, link.Command);
            Assert.Same(proposal, link.CommandParameter);
            var linkCommandReady = modules.Browser.OpenLinkedDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            var linkButtonReady = WaitForButtonEffectivelyEnabledAsync(link);
            Assert.True(await linkCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            await linkButtonReady.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(link.IsEffectivelyEnabled);
            Assert.True(link.Command!.CanExecute(link.CommandParameter));

            var rootOpened = WaitForDocumentAsync(modules.Document, "guide.md", "[Nested guide](docs/guide.md)");
            var linkedOpenFinished = WaitForCommandIdleAfterBusyAsync(modules.Browser.OpenLinkedDocumentCommand.IsExecuting);
            documentPublicationGate.HoldDocumentPublicationCompletion(modules.Document, "guide.md");
            Click(window, link);
            await rootOpened.WaitAsync(TimeSpan.FromSeconds(5));
            await documentPublicationGate.PublicationApplied.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("guide.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.True(modules.Browser.CanGoBack);

            workspaceTabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            workspaceTabs.SelectedIndex = 0;
            Layout(window);
            var back = documentView.FindControl<Button>("BackDocumentButton")!;
            Assert.Same(modules.Browser.BackCommand, back.Command);
            Assert.True(back.IsEnabled);
            Assert.True(modules.Workspace.Operations.IsBusy);
            Assert.False(back.IsEffectivelyEnabled);
            Assert.False(back.Command!.CanExecute(back.CommandParameter));
            Assert.Equal(new[] { "docs/index.md", "guide.md" }, browser.OpenedPaths);

            var returnedToIndex = WaitForDocumentAsync(modules.Document, "docs/index.md", "[Root guide](../guide.md)");
            Click(window, back);
            Assert.Equal(new[] { "docs/index.md", "guide.md" }, browser.OpenedPaths);
            Assert.Equal("guide.md", modules.Document.SelectedDocument?.RelativePath);

            var backCommandReady = modules.Browser.BackCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            var backButtonReady = WaitForButtonEffectivelyEnabledAsync(back);
            documentPublicationGate.ReleasePublication();
            Assert.True(await backCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            await backButtonReady.WaitAsync(TimeSpan.FromSeconds(5));
            await linkedOpenFinished.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(modules.Workspace.Operations.IsBusy);
            Assert.True(back.IsEffectivelyEnabled);
            Assert.True(back.Command!.CanExecute(back.CommandParameter));

            Click(window, back);
            await returnedToIndex.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("docs/index.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal(3, browser.OpenedPaths.Count);
            Assert.Equal(new[] { "docs/index.md", "guide.md", "docs/index.md" }, browser.OpenedPaths);

            // The same path is presented again with a fresh identity; wait until rejection is meaningful.
            var staleProposalCommandReady = modules.Browser.OpenLinkedDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            Assert.True(await staleProposalCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(link.Command.CanExecute(proposal));
            await ((ReactiveCommand<MarkdownLinkProposal, Unit>)link.Command!).Execute(proposal).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(3, browser.OpenedPaths.Count);
            Assert.Equal("docs/index.md", modules.Document.SelectedDocument?.RelativePath);

            // Replacing it with a same-named unscoped preview removes authority and disables the old button proposal.
            modules.Document.SelectedDocument = new MarkdownDocument("docs/index.md", "[Root guide](../guide.md)");
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Null(modules.Browser.ActiveLinkContext);
            Assert.Empty(FindLinkButtons(presenter));
            var unscopedProposalCommandReady = modules.Browser.OpenLinkedDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            Assert.True(await unscopedProposalCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(link.Command.CanExecute(proposal));
            await ((ReactiveCommand<MarkdownLinkProposal, Unit>)link.Command).Execute(proposal).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(3, browser.OpenedPaths.Count);

            // A noncooperative late link-open may not replace a newer presentation.
            var reloadIndex = modules.Browser.Candidates.Single(item => item.RelativePath == "docs/index.md");
            SelectCandidate(list, modules.Browser, reloadIndex);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.Browser.OpenDocumentCommand.Execute(reloadIndex).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Layout(window);
            var delayedButton = FindLinkButtons(presenter).Single();
            var delayedProposal = Assert.IsType<MarkdownLinkProposal>(delayedButton.CommandParameter);
            browser.BlockNextRootOpen();
            var delayedOpen = ((ReactiveCommand<MarkdownLinkProposal, Unit>)delayedButton.Command!)
                .Execute(delayedProposal).ToTask();
            await browser.DelayedOpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var newerPreview = new MarkdownDocument("docs/index.md", "newer unscoped presentation");
            modules.Document.SelectedDocument = newerPreview;
            browser.ReleaseDelayedOpen(new MarkdownDocument("guide.md", "late linked payload"));
            await delayedOpen.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(newerPreview, modules.Document.SelectedDocument);
            Assert.NotEqual(modules.Workspace.Copy.BrowseOpening, modules.Browser.OpeningStatus);
            Assert.DoesNotContain("late linked payload", VisibleText(presenter.Content));
            Assert.Null(modules.Browser.ActiveLinkContext);
        }
        finally
        {
            candidatePublicationGate.ReleasePublication();
            documentPublicationGate.ReleasePublication();
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task MissingLinkTargetStaysUnavailableAndARealRevokeRemovesAuthority()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "missing-link-source");
        var browser = new RelativeLinkBrowser(setup.SourcePath);
        var publicationGate = new GatedUiDispatcher(new AvaloniaUiDispatcher());
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser, uiDispatcher: publicationGate);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            var documentView = window.FindControl<DocumentView>("DocumentView")!;
            var workspaceTabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
            workspaceTabs.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Layout(window);
            var sourceBrowser = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
            var documentList = sourceBrowser.FindControl<TreeView>("SourceDocumentList")!;
            var openButton = sourceBrowser.FindControl<Button>("OpenDocumentButton")!;
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
            browser.BlockNextListing();
            sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await browser.ListingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(modules.Workspace.Operations.IsBusy);

            // Let the list result publish to the actual view, but hold the listing operation open
            // until the early, disabled-button state and the zero-open-call result are observed.
            publicationGate.HoldCandidatePublicationCompletion(modules.Browser, "docs/index.md");
            browser.ReleaseListing();
            await publicationGate.PublicationApplied.WaitAsync(TimeSpan.FromSeconds(5));
            var index = Assert.Single(modules.Browser.Candidates,
                candidate => candidate.RelativePath == "docs/index.md");
            SelectCandidate(documentList, modules.Browser, index);
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Same(index, openButton.CommandParameter);
            Assert.Same(modules.Browser.OpenDocumentCommand, openButton.Command);
            Assert.Same(index, modules.Browser.SelectedCandidate);
            Assert.True(modules.Workspace.Operations.IsBusy, "The listing operation must still be in flight before release.");
            Assert.False(openButton.Command!.CanExecute(openButton.CommandParameter));
            Assert.False(openButton.IsEffectivelyEnabled);
            Assert.Empty(browser.OpenedPaths);
            Assert.Null(modules.Document.SelectedDocument);

            // Preserve the observed early Execute behavior: ReactiveCommand refuses the request while busy.
            await modules.Browser.OpenDocumentCommand.Execute(index).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(browser.OpenedPaths);
            Assert.Null(modules.Document.SelectedDocument);

            var commandReady = modules.Browser.OpenDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            publicationGate.ReleasePublication();
            Assert.True(await commandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(modules.Workspace.Operations.IsBusy);
            Assert.True(openButton.Command!.CanExecute(openButton.CommandParameter));
            Assert.Same(index, openButton.CommandParameter);

            var firstDocument = WaitForDocumentAsync(modules.Document, "docs/index.md", "[Root guide](../guide.md)");
            // Exercise the exact ICommand and CommandParameter bound to the XAML Button.
            // The headless tab host retains this control logically without materializing its visual bounds.
            openButton.Command.Execute(openButton.CommandParameter);
            await firstDocument.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("docs/index.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("[Root guide](../guide.md)", modules.Document.SelectedDocument?.Content);
            Assert.Equal(new[] { "docs/index.md" }, browser.OpenedPaths);
            var presenter = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
            var selectedDocument = Assert.IsType<MarkdownDocument>(modules.Document.SelectedDocument);
            await WaitForPresentedDocumentAsync(presenter, selectedDocument).WaitAsync(TimeSpan.FromSeconds(5));
            Layout(window);
            var linkButton = Assert.Single(FindLinkButtons(presenter));
            var proposal = Assert.IsType<MarkdownLinkProposal>(linkButton.CommandParameter);
            Assert.Same(modules.Browser.OpenLinkedDocumentCommand, linkButton.Command);
            Assert.Same(proposal, linkButton.CommandParameter);
            var linkCommandReady = modules.Browser.OpenLinkedDocumentCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            Assert.True(await linkCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(linkButton.Command!.CanExecute(linkButton.CommandParameter));
            browser.HideRootGuide = true;
            var unavailable = WaitForOpeningStatusAsync(modules.Browser, modules.Workspace.Copy.BrowseOpenUnavailable);
            var linkFinished = WaitForCommandIdleAfterBusyAsync(modules.Browser.OpenLinkedDocumentCommand.IsExecuting);
            linkButton.Command.Execute(linkButton.CommandParameter);
            await unavailable;
            await linkFinished.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(modules.Browser.HasSource);
            Assert.Equal(modules.Workspace.Copy.BrowseOpenUnavailable, modules.Browser.OpeningStatus);
            Assert.NotEqual(modules.Workspace.Copy.BrowseRevoked, modules.Browser.ListingStatus);
            Assert.Equal("docs/index.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.NotNull(modules.Browser.ActiveLinkContext);

            var sourceManager = window.FindControl<SourceManagerView>("SourceManagerView")!;
            var revokeButton = sourceManager.FindControl<Button>("RevokeButton")!;
            Assert.Same(modules.SourceManager.RevokeCommand, revokeButton.Command);
            var revokeCommandReady = modules.SourceManager.RevokeCommand.CanExecute
                .FirstAsync(canExecute => canExecute).ToTask();
            Assert.True(await revokeCommandReady.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(revokeButton.Command!.CanExecute(revokeButton.CommandParameter));
            var revoked = WaitForListingStatusAsync(modules.Browser, modules.Workspace.Copy.BrowseRevoked);
            var revokeFinished = WaitForCommandIdleAfterBusyAsync(modules.SourceManager.RevokeCommand.IsExecuting);
            revokeButton.Command.Execute(revokeButton.CommandParameter);
            await revoked;
            await revokeFinished.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(modules.Browser.HasSource);
            Assert.Equal(modules.Workspace.Copy.BrowseRevoked, modules.Browser.ListingStatus);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.Null(modules.Browser.ActiveLinkContext);
        }
        finally
        {
            browser.ReleaseListing();
            publicationGate.ReleasePublication();
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DelayedBackOpenCannotReplaceNewSameNamedUnscopedPresentation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "delayed-back-source");
        var browser = new RelativeLinkBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        window.Activate();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
        window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!.SelectedItem =
            Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await WaitForCandidateAsync(modules.Browser, "docs/index.md");
        var sourceBrowser = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var index = modules.Browser.Candidates.Single(item => item.RelativePath == "docs/index.md");
        SelectCandidate(sourceBrowser.FindControl<TreeView>("SourceDocumentList")!, modules.Browser, index);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Browser.OpenDocumentCommand.Execute(index).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Layout(window);
        var presenter = window.FindControl<DocumentView>("DocumentView")!.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
        var button = FindLinkButtons(presenter).Single();
        var proposal = Assert.IsType<MarkdownLinkProposal>(button.CommandParameter);
        var openedGuide = WaitForDocumentAsync(modules.Document, "guide.md", "[Nested guide](docs/guide.md)");
        Click(window, button);
        await openedGuide.WaitAsync(TimeSpan.FromSeconds(5));

        browser.BlockNextIndexOpen();
        var backCompleted = WaitForOperationIdleAfterBusyAsync(modules.Workspace);
        Click(window, window.FindControl<DocumentView>("DocumentView")!.FindControl<Button>("BackDocumentButton")!);
        await browser.DelayedBackOpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var newer = new MarkdownDocument("docs/index.md", "newer same-named unscoped document");
        modules.Document.SelectedDocument = newer;
        browser.ReleaseDelayedBackOpen(new MarkdownDocument("docs/index.md", "late back payload"));
        await backCompleted.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(newer, modules.Document.SelectedDocument);
        Assert.DoesNotContain("late back payload", VisibleText(presenter.Content));
        Assert.Null(modules.Browser.ActiveLinkContext);
        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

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
        Dispatcher.UIThread.RunJobs();
        window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        await modules.Workspace.OpenWorkspaceAsync(workspacePath);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        Assert.Same(modules.SourceManager.Sources, sourceList.ItemsSource);
        var listLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnDocumentChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SourceBrowserViewModel.Candidates) && modules.Browser.Candidates.Count == 2)
                listLoaded.TrySetResult();
        }
        modules.Browser.PropertyChanged += OnDocumentChanged;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs();
        await listLoaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        modules.Browser.PropertyChanged -= OnDocumentChanged;
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var documentList = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!.FindControl<TreeView>("SourceDocumentList")!;
        Assert.Same(modules.Browser.TreeRoots, documentList.ItemsSource);
        var candidate = modules.Browser.Candidates.Single(item => item.RelativePath == "chosen.md");
        SelectCandidate(documentList, modules.Browser, candidate);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var openButton = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!.FindControl<Button>("OpenDocumentButton")!;
        Assert.Same(modules.Browser.OpenDocumentCommand, openButton.Command);
        Assert.True(openButton.Command!.CanExecute(candidate));
        await ((ReactiveCommand<MarkdownDocumentCandidate, System.Reactive.Unit>)openButton.Command).Execute(candidate)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("chosen visible preview", modules.Document.SelectedDocument?.Content);
        Assert.Equal("chosen.md", modules.Document.SelectedDocument?.RelativePath);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var preview = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
        Assert.Same(modules.Document.SelectedDocument, preview.Document);
        Assert.IsType<StackPanel>(preview.Content);
        Assert.Contains("chosen visible preview", VisibleText(preview.Content));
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
            if (args.PropertyName == nameof(SourceBrowserViewModel.ListingStatus) && modules.Browser.ListingStatus == modules.Workspace.Copy.BrowseEmpty)
                emptyStatus.TrySetResult();
        }
        modules.Browser.PropertyChanged += OnBrowseChanged;
        await modules.Browser.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
        await emptyStatus.Task.WaitAsync(TimeSpan.FromSeconds(5));
        modules.Browser.PropertyChanged -= OnBrowseChanged;
        var browseView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var browseStatusText = browseView.FindControl<TextBlock>("BrowseStatus")!;
        Assert.Equal(modules.Workspace.Copy.BrowseEmpty, browseStatusText.Text);
        var operationAdmissions = 0;
        using var operationObserver = modules.Workspace.Operations.WhenAnyValue(owner => owner.IsBusy)
            .Subscribe(isBusy => { if (isBusy) operationAdmissions++; });
        var parent = Assert.IsAssignableFrom<Panel>(documentView.Parent);
        var index = parent.Children.IndexOf(documentView);
        var activationCount = 0;
        using var activation = modules.Document.Activator.Activated.Subscribe(_ => activationCount++);
        var browserActivationCount = 0;
        using var browserActivation = modules.Browser.Activator.Activated.Subscribe(_ => browserActivationCount++);
        parent.Children.Remove(documentView);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.English;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        parent.Children.Insert(index, documentView);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.True(activationCount > 0);
        Assert.True(browserActivationCount > 0);
        Assert.Equal("This source contains no supported Markdown documents.", browseStatusText.Text);
        Assert.Equal(0, operationAdmissions);
        modules.Workspace.Language = MaiksB.Studio.Localization.UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal("Diese Quelle enthält keine passenden Markdown-Dokumente.", browseStatusText.Text);
        Assert.Equal(0, operationAdmissions);
        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task SelectingOldListItemDuringRefreshDoesNotDiscardFreshList()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "refresh-source");
        var browser = new RefreshingBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);

        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await WaitForCandidateAsync(modules.Browser, "old.md");
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var browserView = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var list = browserView.FindControl<TreeView>("SourceDocumentList")!;
        Assert.Equal("old.md", Assert.Single(modules.Browser.Candidates).RelativePath);
        var refreshing = modules.Browser.BrowseSourceCommand.Execute().ToTask();
        await browser.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(modules.Workspace.Copy.BrowseLoading, browserView.FindControl<TextBlock>("BrowseStatus")!.Text);

        SelectCandidate(list, modules.Browser, Assert.Single(modules.Browser.Candidates));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        browser.ReleaseRefresh(new MarkdownDocumentListResult(ScanStatus.Incomplete,
            [new MarkdownDocumentCandidate("new.md", 7)], "file-count-limit", setup.SourcePath));
        await refreshing.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);

        Assert.Equal("new.md", Assert.Single(modules.Browser.Candidates).RelativePath);
        Assert.Same(modules.Browser.TreeRoots, list.ItemsSource);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, browserView.FindControl<TextBlock>("BrowseStatus")!.Text);
        Assert.Null(modules.Browser.SelectedCandidate);

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task NoWorkspaceImportSnapshotAllowsSelectingEitherScannedPreviewOnly()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var importPath = Path.Combine(root.Path, "imported-folder");
        var workspacePath = Path.Combine(root.Path, "workspace");
        Directory.CreateDirectory(importPath);
        Directory.CreateDirectory(workspacePath);
        await File.WriteAllTextAsync(Path.Combine(importPath, "first.md"), "first imported preview");
        await File.WriteAllTextAsync(Path.Combine(importPath, "second.md"), "second imported preview");

        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Null(modules.Workspace.Presentation.CaptureOwner().Session);
        await modules.SourceManager.ImportFolderAsync(importPath);

        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var previewList = documentView.FindControl<ListBox>("ScannedPreviewList")!;
        var sourceView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var sourceList = sourceView.FindControl<TreeView>("SourceDocumentList")!;
        Assert.Equal(ScanStatus.Complete, modules.Document.Scan?.Status);
        Assert.Equal(2, modules.Document.ScannedPreviewDocuments.Count);
        Assert.True(previewList.IsVisible);
        Assert.False(sourceList.IsVisible);
        Assert.Empty(modules.SourceManager.Sources);
        Assert.Empty(modules.Search.Results);

        var second = modules.Document.ScannedPreviewDocuments.Single(item => item.RelativePath == "second.md");
        previewList.SelectedItem = second;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Same(second, modules.Document.SelectedDocument);
        var presenter = documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
        Assert.Same(second, presenter.Document);
        Assert.Contains("second imported preview", VisibleText(presenter.Content));

        await modules.Workspace.OpenWorkspaceAsync(workspacePath);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Null(modules.Document.Scan);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Empty(modules.Document.ScannedPreviewDocuments);
        Assert.False(previewList.IsVisible);
        Assert.False(sourceList.IsVisible);
        Assert.Empty(modules.SourceManager.Sources);

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task WorkspaceAdoptionRejectsLateNoncooperativeOpenFromPreviousWorkspace()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "workspace-a-source");
        var workspaceBPath = Path.Combine(root.Path, "workspace-b");
        Directory.CreateDirectory(workspaceBPath);
        var browser = new BlockedFirstDocumentBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);

        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await WaitForCandidateAsync(modules.Browser, "first.md");
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var browserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var list = browserView.FindControl<TreeView>("SourceDocumentList")!;
        var candidate = modules.Browser.Candidates.Single(item => item.RelativePath == "first.md");
        SelectCandidate(list, modules.Browser, candidate);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var opening = modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask();
        await browser.FirstOpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(modules.Workspace.Copy.BrowseOpening,
            browserView.FindControl<TextBlock>("OpenDocumentStatus")!.Text);

        // This is the existing explicit workspace-open/adoption API; no UI command is enabled during busy work.
        await modules.Workspace.OpenWorkspaceAsync(workspaceBPath);
        Assert.Equal(Path.GetFullPath(workspaceBPath), modules.Workspace.WorkspacePath);
        Assert.Empty(modules.SourceManager.Sources);
        Assert.Empty(modules.Browser.Candidates);
        Assert.Empty(modules.Browser.TreeRoots);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Null(modules.Document.Scan);
        Assert.Empty(modules.Search.Results);
        Assert.Equal(modules.Workspace.Copy.BrowseUnselected, modules.Browser.ListingStatus);

        browser.ReleaseFirstOpen(new MarkdownDocument(candidate.RelativePath, "late workspace A payload"));
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal(Path.GetFullPath(workspaceBPath), modules.Workspace.WorkspacePath);
        Assert.Empty(modules.Browser.Candidates);
        Assert.Empty(modules.Browser.TreeRoots);
        Assert.Equal(string.Empty, modules.Browser.OpeningStatus);
        Assert.Equal(modules.Workspace.Copy.BrowseUnselected, modules.Browser.ListingStatus);
        Assert.Equal(modules.Workspace.Copy.BrowseUnselected, browserView.FindControl<TextBlock>("BrowseStatus")!.Text);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Null(modules.Document.Scan);
        Assert.Null(documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!.Document);
        Assert.DoesNotContain("late workspace A payload", VisibleText(
            documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!.Content));

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task RevocationCommandIsSerializedAgainstActiveBrowserOpen()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "serialized-revoke-source");
        var browser = new BlockedFirstDocumentBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
        var sourcesView = window.FindControl<SourceManagerView>("SourceManagerView")!;
        var sourceList = sourcesView.FindControl<ListBox>("SourceListBox")!;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await WaitForCandidateAsync(modules.Browser, "first.md");
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var browserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var list = browserView.FindControl<TreeView>("SourceDocumentList")!;
        var candidate = modules.Browser.Candidates.Single(item => item.RelativePath == "first.md");
        SelectCandidate(list, modules.Browser, candidate);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var opening = modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask();
        await browser.FirstOpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var revokeButton = sourcesView.FindControl<Button>("RevokeButton")!;
        Assert.False(revokeButton.Command!.CanExecute(Unit.Default));
        Assert.False(revokeButton.IsEffectivelyEnabled);
        Assert.True((await modules.Workspace.Presentation.CaptureOwner().Session!
            .GetSourceGrantsAsync(modules.Workspace.Presentation.CaptureOwner().Session!.Id, CancellationToken.None))
            .Single().IsEnabled);

        browser.ReleaseFirstOpen(new MarkdownDocument(candidate.RelativePath, "opened before serialized revoke"));
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Assert.Equal("opened before serialized revoke", modules.Document.SelectedDocument?.Content);
        Assert.True(revokeButton.Command.CanExecute(Unit.Default));

        await modules.SourceManager.RevokeCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(modules.Browser.Candidates);
        Assert.Empty(modules.Browser.TreeRoots);
        Assert.Null(modules.Browser.SelectedCandidate);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Null(documentView.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!.Document);
        Assert.Equal(modules.Workspace.Copy.BrowseRevoked, modules.Browser.ListingStatus);
        Assert.False((await modules.Workspace.Presentation.CaptureOwner().Session!
            .GetSourceGrantsAsync(modules.Workspace.Presentation.CaptureOwner().Session!.Id, CancellationToken.None))
            .Single().IsEnabled);

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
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
        var tabs = window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!;
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        tabs.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        var aStarted = browser.FirstAListStarted.Task;
        var waitForB = WaitForCandidateAsync(modules.Browser, "b.md");
        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantA.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal(grantA.SourceId, modules.SourceManager.SelectedSource?.SourceId);
        await aStarted.WaitAsync(TimeSpan.FromSeconds(5));

        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantB.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var waitForAAgain = WaitForCandidateAsync(modules.Browser, "a-current.md");
        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantA.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        // A1 remains blocked through B and the return to the same A source ID.
        Assert.False(waitForB.IsCompleted);
        browser.ReleaseFirstAList(new MarkdownDocumentListResult(ScanStatus.Complete,
            [new MarkdownDocumentCandidate("stale-a.md", 7)], SourcePath: sourceAPath));
        await waitForAAgain.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Assert.Equal("a-current.md", Assert.Single(modules.Browser.Candidates).RelativePath);
        Assert.DoesNotContain(modules.Browser.Candidates, item => item.RelativePath == "stale-a.md");
        Assert.DoesNotContain(modules.Browser.Candidates, item => item.RelativePath == "b.md");

        var candidate = Assert.Single(modules.Browser.Candidates);
        var browserView = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var documentList = browserView.FindControl<TreeView>("SourceDocumentList")!;
        SelectCandidate(documentList, modules.Browser, candidate);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var open = modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask();
        await browser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var nextB = WaitForCandidateAsync(modules.Browser, "b.md");
        sourceList.SelectedItem = modules.SourceManager.Sources.Single(item => item.SourceId == grantB.SourceId);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        browser.ReleaseOpen(new MarkdownDocument(candidate.RelativePath, "late stale A payload"));
        await open.WaitAsync(TimeSpan.FromSeconds(5));
        await nextB.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Equal("b.md", Assert.Single(modules.Browser.Candidates).RelativePath);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, modules.Browser.ListingStatus);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        var bCandidate = Assert.Single(modules.Browser.Candidates);
        SelectCandidate(documentList, modules.Browser, bCandidate);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Browser.OpenDocumentCommand.Execute(bCandidate).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("current", modules.Document.SelectedDocument?.Content);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, modules.Browser.ListingStatus);
        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DeselectingBlockedCandidateDoesNotLeaveListingInLoadingAndNextCandidateOpensVisibly()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "two-document-source");
        Directory.CreateDirectory(setup.SourcePath);
        var browser = new BlockedFirstDocumentBrowser(setup.SourcePath);
        var originalScheduler = RxApp.MainThreadScheduler;
        var readinessScheduler = new GatedOutputScheduler(originalScheduler);
        (DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
            SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) modules;
        try
        {
            RxApp.MainThreadScheduler = readinessScheduler;
            modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        }
        finally { RxApp.MainThreadScheduler = originalScheduler; }
        using var commandExecution = modules.Browser.OpenDocumentCommand.IsExecuting.Subscribe(readinessScheduler.RecordExecution);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        var browserActivations = 0;
        using var browserActivation = modules.Browser.Activator.Activated.Subscribe(_ => browserActivations++);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
        var tabs = window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!;
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        tabs.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.True(browserActivations > 0, "The document module did not activate its source browser.");

        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.NotNull(modules.SourceManager.SelectedSource);
        await WaitForCandidateAsync(modules.Browser, "first.md");
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var list = view.FindControl<TreeView>("SourceDocumentList")!;
        var openingText = view.FindControl<TextBlock>("OpenDocumentStatus")!;
        var listingText = view.FindControl<TextBlock>("BrowseStatus")!;
        var first = modules.Browser.Candidates.Single(item => item.RelativePath == "first.md");
        SelectCandidate(list, modules.Browser, first);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var openButton = view.FindControl<Button>("OpenDocumentButton")!;
        Assert.Same(first, openButton.CommandParameter);
        Assert.True(openButton.Command!.CanExecute(first));
        var open = modules.Browser.OpenDocumentCommand.Execute(first).ToTask();
        await browser.FirstOpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(modules.Workspace.Copy.BrowseOpening, openingText.Text);

        modules.Workspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal("Opening document …", openingText.Text);
        Assert.Equal("The list is incomplete because a safety limit was reached.", listingText.Text);
        modules.Workspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal("Dokument wird geöffnet …", openingText.Text);

        // Clearing the actual tree selection invalidates this open generation while the fake ignores cancellation.
        list.SelectedItem = null;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Null(modules.Browser.SelectedCandidate);
        Assert.Equal(string.Empty, modules.Browser.OpeningStatus);
        Assert.Equal(string.Empty, openingText.Text);
        Assert.True(readinessScheduler.IsExecuting);
        readinessScheduler.Hold = true;
        browser.ReleaseFirstOpen(new MarkdownDocument("first.md", "late deselected payload"));
        await open.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.NotEqual(modules.Workspace.Copy.BrowseLoading, modules.Browser.ListingStatus);
        Assert.Equal(string.Empty, modules.Browser.OpeningStatus);

        var second = modules.Browser.Candidates.Single(item => item.RelativePath == "second.md");
        SelectCandidate(list, modules.Browser, second);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Same(second, openButton.CommandParameter);
        Assert.Same(second, modules.Browser.SelectedCandidate);
        Assert.False(modules.Document.Operations.IsBusy);
        Assert.True(readinessScheduler.IsExecuting);
        Assert.False(openButton.Command.CanExecute(second));

        readinessScheduler.Resume();
        Assert.True(await modules.Browser.OpenDocumentCommand.CanExecute.FirstAsync(canExecute => canExecute)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(readinessScheduler.IsExecuting);
        Assert.True(openButton.Command.CanExecute(second));
        await ((ReactiveCommand<MarkdownDocumentCandidate, Unit>)openButton.Command).Execute(second)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("current second document", modules.Document.SelectedDocument?.Content);
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var presenter = window.FindControl<DocumentView>("DocumentView")!.FindControl<MarkdownDocumentPresenter>("MarkdownPreview")!;
        Assert.Same(modules.Document.SelectedDocument, presenter.Document);
        Assert.Contains("current second document", VisibleText(presenter.Content));

        var listCalls = browser.ListCalls;
        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var parent = Assert.IsAssignableFrom<Panel>(documentView.Parent);
        var index = parent.Children.IndexOf(documentView);
        var activations = 0;
        using var activated = modules.Browser.Activator.Activated.Subscribe(_ => activations++);
        parent.Children.Remove(documentView);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        modules.Workspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        parent.Children.Insert(index, documentView);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.True(activations > 0);
        Assert.Equal("The list is incomplete because a safety limit was reached.", listingText.Text);
        Assert.Equal(listCalls, browser.ListCalls);
        modules.Workspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal(modules.Workspace.Copy.BrowseIncomplete, listingText.Text);
        Assert.Equal(listCalls, browser.ListCalls);

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless"), Trait("Suite", "Integration")]
    public async Task UnavailableDeselectedAndRevokedSourceStatusesAreDistinctAndClearPreview()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "source-status-checks");
        Directory.CreateDirectory(setup.SourcePath);
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "selected.md"), "source preview before revoke");
        var browser = new SwitchableAvailabilityBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
        var tabs = window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!;
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        tabs.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        var source = Assert.Single(modules.SourceManager.Sources);
        var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var status = view.FindControl<TextBlock>("BrowseStatus")!;

        browser.ReturnUnavailable = true;
        var unavailable = WaitForListingStatusAsync(modules.Browser, modules.Workspace.Copy.BrowseUnavailable);
        sourceList.SelectedItem = source;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal(source.SourceId, modules.SourceManager.SelectedSource?.SourceId);
        await unavailable.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(modules.Workspace.Copy.BrowseUnavailable, status.Text);
        Assert.NotEqual(modules.Workspace.Copy.BrowseRevoked, status.Text);

        browser.ReturnUnavailable = false;
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        await modules.Browser.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(modules.Browser.Candidates, item => item.RelativePath == "selected.md");
        var documentList = view.FindControl<TreeView>("SourceDocumentList")!;
        SelectCandidate(documentList, modules.Browser, Assert.Single(modules.Browser.Candidates));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Browser.OpenDocumentCommand.Execute(modules.Browser.SelectedCandidate!).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("source preview before revoke", modules.Document.SelectedDocument?.Content);

        sourceList.SelectedItem = null;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Empty(modules.Browser.Candidates);
        Assert.Empty(modules.Browser.TreeRoots);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Equal(modules.Workspace.Copy.BrowseUnselected, status.Text);

        var reloaded = WaitForCandidateAsync(modules.Browser, "selected.md");
        sourceList.SelectedItem = source;
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Browser.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        await reloaded.WaitAsync(TimeSpan.FromSeconds(5));
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        SelectCandidate(documentList, modules.Browser, Assert.Single(modules.Browser.Candidates));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Browser.OpenDocumentCommand.Execute(modules.Browser.SelectedCandidate!).ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("source preview before revoke", modules.Document.SelectedDocument?.Content);
        await modules.SourceManager.RevokeCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(modules.Browser.Candidates);
        Assert.Empty(modules.Browser.TreeRoots);
        Assert.Null(modules.Browser.SelectedCandidate);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Equal(modules.Workspace.Copy.BrowseRevoked, modules.Browser.ListingStatus);
        Assert.Equal(modules.Workspace.Copy.BrowseRevoked, status.Text);

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ShutdownDiscardsANoncooperativeDocumentOpenAfterViewDeactivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "shutdown-source");
        var browser = new BlockedFirstDocumentBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);

        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await WaitForCandidateAsync(modules.Browser, "first.md");
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);

        var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var list = view.FindControl<TreeView>("SourceDocumentList")!;
        var first = modules.Browser.Candidates.Single(candidate => candidate.RelativePath == "first.md");
        SelectCandidate(list, modules.Browser, first);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var open = modules.Browser.OpenDocumentCommand.Execute(first).ToTask();
        await browser.FirstOpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(modules.Workspace.Copy.BrowseOpening, view.FindControl<TextBlock>("OpenDocumentStatus")!.Text);

        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal(modules.Workspace.Copy.BrowseCancelled, modules.Browser.OpeningStatus);
        browser.ReleaseFirstOpen(new MarkdownDocument(first.RelativePath, "late shutdown payload"));
        await open.WaitAsync(TimeSpan.FromSeconds(5));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Equal(modules.Workspace.Copy.BrowseCancelled, modules.Browser.OpeningStatus);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task UserCancellationIsVisibleWithoutReplacingTheCurrentListing()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "cancel-open-source");
        var browser = new CancellationAwareDocumentBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        window.Show();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
        var sourceList = window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!;
        sourceList.SelectedItem = Assert.Single(modules.SourceManager.Sources);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await WaitForCandidateAsync(modules.Browser, "cancel.md");
        await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
        var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
        var candidate = Assert.Single(modules.Browser.Candidates);
        SelectCandidate(view.FindControl<TreeView>("SourceDocumentList")!, modules.Browser, candidate);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        var opening = modules.Browser.OpenDocumentCommand.Execute(candidate).ToTask();
        await browser.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(modules.Workspace.Copy.BrowseOpening, view.FindControl<TextBlock>("OpenDocumentStatus")!.Text);

        modules.Workspace.Operations.CancelOperationCommand.Execute(Unit.Default).Subscribe();
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Assert.Equal(modules.Workspace.Copy.BrowseCancelled, modules.Browser.OpeningStatus);
        Assert.Equal(modules.Workspace.Copy.BrowseCancelled, view.FindControl<TextBlock>("OpenDocumentStatus")!.Text);
        Assert.Equal(string.Empty, modules.Browser.ListingStatus);
        Assert.Null(modules.Document.SelectedDocument);
        window.Close();
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DuplicateComparisonUsesExplicitPairAndDisplaysOnlyCheckedEvidence()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "duplicate-source");
        const string text = "private synthetic text";
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "a.md"), text);
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "b.md"), text);
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "c.md"), "not the same text");
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!
                .SelectedItem = Assert.Single(modules.SourceManager.Sources);
            await WaitForCandidateAsync(modules.Browser, "c.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
            view.FindControl<Expander>("DuplicateComparisonPanel")!.IsExpanded = true;
            var first = view.FindControl<ComboBox>("ComparisonFirstSelector")!;
            var second = view.FindControl<ComboBox>("ComparisonSecondSelector")!;
            var button = view.FindControl<Button>("CompareTextButton")!;
            var evidence = view.FindControl<TextBlock>("ComparisonEvidenceText")!;
            var status = view.FindControl<TextBlock>("ComparisonStatusText")!;
            var review = view.FindControl<Expander>("KnowledgeReviewPanel")!;
            var reason = view.FindControl<TextBox>("KnowledgeReviewReason")!;
            var gap = view.FindControl<Button>("MarkKnowledgeGapButton")!;
            var contradiction = view.FindControl<Button>("MarkContradictionButton")!;
            var draft = view.FindControl<TextBox>("KnowledgeReviewDraft")!;
            var discard = view.FindControl<Button>("ClearReviewCandidateButton")!;
            Dispatcher.UIThread.RunJobs();
            Assert.False(button.Command!.CanExecute(Unit.Default));
            Assert.Same(modules.Browser.CompareTextCommand, button.Command);
            Assert.False(review.IsVisible);
            Assert.False(modules.Browser.HasReviewPair);
            modules.Browser.ReviewReason = "must not survive without evidence";
            Assert.Empty(modules.Browser.ReviewReason);
            Assert.Null(first.SelectedItem);
            Assert.Null(second.SelectedItem);
            Assert.Empty(modules.Browser.ComparisonEvidence);

            var a = modules.Browser.Candidates.Single(candidate => candidate.RelativePath == "a.md");
            var b = modules.Browser.Candidates.Single(candidate => candidate.RelativePath == "b.md");
            var c = modules.Browser.Candidates.Single(candidate => candidate.RelativePath == "c.md");
            first.SelectedItem = a;
            second.SelectedItem = a;
            Dispatcher.UIThread.RunJobs();
            Assert.False(button.Command.CanExecute(Unit.Default));
            second.SelectedItem = b;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(a, modules.Browser.ComparisonFirst);
            Assert.Same(b, modules.Browser.ComparisonSecond);
            Assert.True(button.Command.CanExecute(Unit.Default));
            await modules.Browser.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(modules.Browser.ComparisonCopy.Identical, status.Text);
            Assert.Contains("a.md", evidence.Text!, StringComparison.Ordinal);
            Assert.Contains("b.md", evidence.Text!, StringComparison.Ordinal);
            Assert.Contains(DocumentRevision.Compute(text), evidence.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain(text, evidence.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain(setup.SourcePath, evidence.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain("c.md", evidence.Text!, StringComparison.Ordinal);
            Assert.Null(modules.Document.SelectedDocument);
            Assert.True(review.IsVisible);
            review.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            Assert.False(gap.Command!.CanExecute(Unit.Default));
            Assert.False(contradiction.Command!.CanExecute(Unit.Default));
            Assert.False(draft.IsVisible);
            reason.Text = "Both documents omit the definition I need.";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(reason.Text, modules.Browser.ReviewReason);
            Assert.True(gap.Command.CanExecute(Unit.Default));
            Assert.False(contradiction.Command.CanExecute(Unit.Default));
            await modules.Browser.MarkKnowledgeGapCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.True(draft.IsVisible);
            Assert.Contains(modules.Browser.ComparisonCopy.ManualCandidate, draft.Text!, StringComparison.Ordinal);
            Assert.Contains(modules.Browser.ComparisonCopy.PossibleGap, draft.Text!, StringComparison.Ordinal);
            Assert.Contains("a.md", draft.Text!, StringComparison.Ordinal);
            Assert.Contains("b.md", draft.Text!, StringComparison.Ordinal);
            Assert.Contains(DocumentRevision.Compute(text), draft.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain(text, draft.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain(setup.SourcePath, draft.Text!, StringComparison.Ordinal);
            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Text identical at the time of comparison (duplicate candidate, no merge).", status.Text);
            Assert.Contains("Checked text revision", evidence.Text!, StringComparison.Ordinal);
            Assert.Contains("Manual candidate – not verified", draft.Text!, StringComparison.Ordinal);
            Assert.Contains("Both documents omit the definition I need.", draft.Text!, StringComparison.Ordinal);

            second.SelectedItem = c;
            Dispatcher.UIThread.RunJobs();
            Assert.False(modules.Browser.HasReviewPair);
            Assert.Empty(modules.Browser.ReviewReason);
            Assert.Empty(modules.Browser.ReviewCandidateText);
            Assert.False(draft.IsVisible);
            Assert.Empty(modules.Browser.ComparisonEvidence);
            await modules.Browser.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(modules.Browser.ComparisonCopy.Different, status.Text);
            Assert.Empty(modules.Browser.ComparisonEvidence);
            Assert.True(modules.Browser.HasReviewPair);
            Assert.False(modules.Browser.HasReviewCandidate);
            Assert.False(contradiction.Command.CanExecute(Unit.Default)); // Different does not mean contradictory.
            modules.Browser.ReviewReason = new string('x', 513);
            Assert.Empty(modules.Browser.ReviewReason);
            reason.Text = "  ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(contradiction.Command.CanExecute(Unit.Default));
            reason.Text = "Check whether these statements use the same assumptions.";
            Dispatcher.UIThread.RunJobs();
            Assert.True(contradiction.Command.CanExecute(Unit.Default));
            await modules.Browser.MarkContradictionCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.True(draft.IsVisible);
            Assert.Contains("Possible contradiction", draft.Text!, StringComparison.Ordinal);
            Assert.Contains("Manual candidate – not verified", draft.Text!, StringComparison.Ordinal);
            Assert.Contains(DocumentRevision.Compute(text), draft.Text!, StringComparison.Ordinal);
            Assert.Contains(DocumentRevision.Compute("not the same text"), draft.Text!, StringComparison.Ordinal);
            Assert.Contains("c.md", draft.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain("b.md", draft.Text!, StringComparison.Ordinal);
            Assert.DoesNotContain("not the same text", draft.Text!, StringComparison.Ordinal);
            reason.Text = "Changed hypothesis";
            Dispatcher.UIThread.RunJobs();
            Assert.False(draft.IsVisible);
            Assert.Empty(modules.Browser.ReviewCandidateText);
            await modules.Browser.MarkContradictionCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await modules.Browser.ClearReviewCandidateCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.False(discard.IsVisible);
            Assert.Empty(modules.Browser.ReviewReason);
            await modules.Browser.BrowseSourceCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(modules.Browser.ComparisonFirst);
            Assert.Null(modules.Browser.ComparisonSecond);
            Assert.Empty(modules.Browser.ComparisonEvidence);
            Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(setup.SourcePath, "a.md")));
            Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(setup.SourcePath, "b.md")));

            first.SelectedItem = modules.Browser.Candidates.Single(candidate => candidate.RelativePath == "a.md");
            second.SelectedItem = modules.Browser.Candidates.Single(candidate => candidate.RelativePath == "b.md");
            Dispatcher.UIThread.RunJobs();
            await modules.Browser.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotEmpty(modules.Browser.ComparisonEvidence);
            modules.Browser.ReviewReason = "A remaining user hypothesis";
            await modules.Browser.MarkKnowledgeGapCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(modules.Browser.HasReviewCandidate);
            var otherWorkspace = Directory.CreateDirectory(Path.Combine(root.Path, "other-workspace")).FullName;
            await modules.Workspace.OpenWorkspaceAsync(otherWorkspace);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(modules.Browser.ComparisonFirst);
            Assert.Null(modules.Browser.ComparisonSecond);
            Assert.Empty(modules.Browser.ComparisonEvidence);
            Assert.False(modules.Browser.CanCompareSelection);
            Assert.False(modules.Browser.HasReviewPair);
            Assert.Empty(modules.Browser.ReviewReason);
            Assert.Empty(modules.Browser.ReviewCandidateText);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DuplicateComparisonDoesNotReadBeforeCommandAndDiscardsChangedSelectionOrRevokedSource()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "duplicate-delayed-source");
        // The delayed browser supplies these same bytes. Its real reconciliation watcher
        // must not see an empty inventory and legitimately withdraw the comparison.
        foreach (var name in new[] { "a.md", "b.md", "c.md" })
            await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, name), "same");
        var browser = new DelayedDuplicateBrowser(setup.SourcePath);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            window.FindControl<DocumentView>("DocumentView")!.FindControl<TabControl>("WorkspaceTabs")!.SelectedIndex = 0;
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            window.FindControl<SourceManagerView>("SourceManagerView")!.FindControl<ListBox>("SourceListBox")!
                .SelectedItem = Assert.Single(modules.SourceManager.Sources);
            await WaitForCandidateAsync(modules.Browser, "b.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            var vm = modules.Browser;
            var a = vm.Candidates.Single(candidate => candidate.RelativePath == "a.md");
            var b = vm.Candidates.Single(candidate => candidate.RelativePath == "b.md");
            var c = vm.Candidates.Single(candidate => candidate.RelativePath == "c.md");
            vm.ComparisonFirst = new MarkdownDocumentCandidate(a.RelativePath, a.Length);
            Assert.Null(vm.ComparisonFirst); // A value-equal object is not from the presented inventory.
            vm.ComparisonFirst = a;
            vm.ComparisonSecond = b;
            Assert.Empty(browser.Reads);
            var compare = vm.CompareTextCommand.Execute().ToTask();
            await browser.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(vm.ComparisonCopy.Checking, vm.ComparisonStatus);
            vm.ComparisonSecond = c;
            browser.Release.TrySetResult();
            await compare.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(vm.ComparisonCopy.Hint, vm.ComparisonStatus);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.Equal(new[] { "a.md" }, browser.Reads.ToArray());
            Assert.False(modules.Workspace.Operations.IsBusy);

            vm.ComparisonSecond = b;
            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(vm.ComparisonCopy.Identical, vm.ComparisonStatus);
            Assert.Equal(new[] { "a.md", "a.md", "b.md", "a.md", "b.md" }, browser.Reads.ToArray());
            Assert.NotEmpty(vm.ComparisonEvidence);
            await modules.SourceManager.RevokeCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(vm.ComparisonFirst);
            Assert.Null(vm.ComparisonSecond);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.False(vm.CanCompareSelection);
        }
        finally
        {
            browser.Release.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateComparisonWithdrawsEvidenceWhenEitherComparedSourceChanges(bool initiallyEqual)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "first-observed-source");
        var other = Directory.CreateDirectory(Path.Combine(root.Path, "second-observed-source")).FullName;
        const string text = "same text";
        const string different = "diff text";
        var firstPath = Path.Combine(setup.SourcePath, "same.md");
        await File.WriteAllTextAsync(firstPath, text);
        await File.WriteAllTextAsync(Path.Combine(other, "same.md"), initiallyEqual ? text : different);
        var notifiers = new Dictionary<string, ComparisonNotifications>();
        var factory = new WorkspaceResourcesFactory(new MarkdownSourceScanner(), (_, grant, _) =>
        {
            var notifier = new ComparisonNotifications();
            notifiers[grant.SourceId] = notifier;
            return notifier;
        });
        var modules = WorkspaceViewModelFixture.Create(resourcesFactory: factory);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            await modules.SourceManager.ImportFolderAsync(other);
            var firstGrant = Assert.Single(modules.SourceManager.Sources, g => g.Root == setup.SourcePath);
            var secondGrant = Assert.Single(modules.SourceManager.Sources, g => g.Root == other);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var vm = modules.Browser;
            modules.SourceManager.SelectedSource = firstGrant;
            await WaitForCandidateAsync(vm, "same.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            vm.ComparisonFirst = Assert.Single(vm.Candidates);
            await vm.PinComparisonFirstCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            modules.SourceManager.SelectedSource = secondGrant;
            await WaitForCandidateAsync(vm, "same.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            vm.ComparisonSecond = Assert.Single(vm.Candidates);
            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            var originalStatus = initiallyEqual ? vm.ComparisonCopy.Identical : vm.ComparisonCopy.Different;
            Assert.Equal(originalStatus, vm.ComparisonStatus);
            vm.ReviewReason = "Manually check these two references.";
            await vm.MarkKnowledgeGapCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.HasReviewCandidate);
            Assert.Contains(firstGrant.SourceId, vm.ReviewCandidateText, StringComparison.Ordinal);
            Assert.Contains(secondGrant.SourceId, vm.ReviewCandidateText, StringComparison.Ordinal);
            var oldFirst = notifiers[firstGrant.SourceId].CaptureObservers();
            Assert.NotNull(oldFirst);
            MarkdownScanResult Scan(SourceGrant grant, string content, SourceGrant? observed = null) =>
                new(ScanStatus.Complete, [new("same.md", content), new("unrelated.md", "unrelated edit")], SourcePath: grant.Root)
                    { WorkspaceId = owner.Session!.Id, Grant = observed ?? grant };
            void Publish(Action<BackgroundReconciliationNotice> observer, long generation, MarkdownScanResult scan)
            {
                observer(new(generation, new(SourceReconciliationDisposition.Indexed, scan)));
                Dispatcher.UIThread.RunJobs();
            }

            // Wrong grant, older hint and unrelated changes cannot invalidate checked revisions.
            Publish(oldFirst!, 0, Scan(firstGrant, different));
            Publish(oldFirst!, 1, Scan(firstGrant, different, firstGrant with { Generation = firstGrant.Generation + 1 }));
            Publish(oldFirst!, 1, Scan(firstGrant, text));
            Assert.Equal(originalStatus, vm.ComparisonStatus);
            Assert.True(vm.HasReviewCandidate);
            // Two real scans can share one hint generation. The second reports the changed pinned source.
            await File.WriteAllTextAsync(firstPath, different);
            Publish(oldFirst!, 1, Scan(firstGrant, different));
            Assert.Equal(vm.ComparisonCopy.Stale, vm.ComparisonStatus);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.False(vm.HasReviewPair);
            Assert.Empty(vm.ReviewReason);
            Assert.Empty(vm.ReviewCandidateText);
            Assert.True(vm.HasPinnedComparison);
            Assert.True(vm.CanCompareSelection);

            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            var newStatus = initiallyEqual ? vm.ComparisonCopy.Different : vm.ComparisonCopy.Identical;
            Assert.Equal(newStatus, vm.ComparisonStatus);
            Publish(oldFirst!, 2, Scan(firstGrant, text));
            Assert.Equal(newStatus, vm.ComparisonStatus);

            vm.ReviewReason = "New comparison only.";
            await vm.MarkKnowledgeGapCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.HasReviewCandidate);
            var currentSecond = notifiers[secondGrant.SourceId].CaptureObservers();
            Assert.NotNull(currentSecond);
            Publish(currentSecond!, 3, Scan(secondGrant, initiallyEqual ? different : text));
            Assert.Equal(vm.ComparisonCopy.Stale, vm.ComparisonStatus);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.False(vm.HasReviewPair);
            Assert.Empty(vm.ReviewReason);
            Assert.Empty(vm.ReviewCandidateText);
            Assert.True(vm.CanCompareSelection);
            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(newStatus, vm.ComparisonStatus);
            var currentEpoch = modules.Workspace.Presentation.SourceEpoch(secondGrant.SourceId);
            var changedScan = Scan(secondGrant, initiallyEqual ? different : text);
            modules.Document.ApplySourceScan(new SourceScanPresentation(changedScan, secondGrant.SourceId,
                owner.Session, owner.WorkspaceEpoch, currentEpoch + 1, null, CancellationToken.None));
            Assert.Equal(newStatus, vm.ComparisonStatus);
            modules.Document.ApplySourceScan(new SourceScanPresentation(changedScan, secondGrant.SourceId,
                owner.Session, owner.WorkspaceEpoch, currentEpoch, null, CancellationToken.None));
            Assert.Equal(vm.ComparisonCopy.Stale, vm.ComparisonStatus);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.False(vm.HasReviewPair);
            Assert.Empty(vm.ReviewReason);
            Assert.Empty(vm.ReviewCandidateText);
            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(newStatus, vm.ComparisonStatus);
            var activeSecond = notifiers[secondGrant.SourceId].CaptureObservers()!;
            activeSecond(new(5, new(SourceReconciliationDisposition.IndexFailed)));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.ComparisonCopy.Stale, vm.ComparisonStatus);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.False(vm.HasReviewPair);
            Assert.Empty(vm.ReviewReason);
            Assert.Empty(vm.ReviewCandidateText);
            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            vm.ReviewReason = "Active hypothesis before revocation.";
            await vm.MarkKnowledgeGapCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.HasReviewCandidate);
            modules.Browser.OnSourceRevoked(firstGrant.SourceId);
            Assert.False(vm.HasPinnedComparison);
            Assert.False(vm.CanCompareSelection);
            Assert.False(vm.HasReviewPair);
            Assert.Empty(vm.ReviewReason);
            Assert.Empty(vm.ReviewCandidateText);
            Publish(currentSecond!, 4, Scan(secondGrant, text));
            Assert.Empty(vm.ComparisonEvidence);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task RealWatcherWithdrawsIdenticalTextEvidenceAfterConfirmedIndexChange()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "watched-comparison");
        const string text = "same text";
        var first = Path.Combine(setup.SourcePath, "a.md");
        var second = Path.Combine(setup.SourcePath, "b.md");
        await File.WriteAllTextAsync(first, text);
        await File.WriteAllTextAsync(second, text);
        var modules = WorkspaceViewModelFixture.Create();
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            var grant = Assert.Single(modules.SourceManager.Sources);
            modules.SourceManager.SelectedSource = grant;
            var vm = modules.Browser;
            await WaitForCandidateAsync(vm, "b.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
            view.FindControl<Expander>("DuplicateComparisonPanel")!.IsExpanded = true;
            var status = view.FindControl<TextBlock>("ComparisonStatusText")!;
            var evidence = view.FindControl<TextBlock>("ComparisonEvidenceText")!;
            vm.ComparisonFirst = vm.Candidates.Single(c => c.RelativePath == "a.md");
            vm.ComparisonSecond = vm.Candidates.Single(c => c.RelativePath == "b.md");
            await vm.CompareTextCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.ComparisonCopy.Identical, status.Text);
            Assert.NotEmpty(evidence.Text!);
            var owner = modules.Workspace.Presentation.CaptureOwner();
            var watcher = Assert.IsType<MarkdownSourceReconciler>(owner.Resources!.GetReconciler(grant.SourceId));
            await File.WriteAllTextAsync(second, "differentuniquecomparisoncontent");
            watcher.SignalForReconciliation();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (vm.ComparisonStatus != vm.ComparisonCopy.Stale)
                await Task.Delay(10, timeout.Token);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.ComparisonCopy.Stale, status.Text);
            Assert.Empty(evidence.Text!);
            Assert.True(vm.CanCompareSelection);
            modules.Workspace.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Comparison no longer confirmed. Please compare again.", status.Text);
            modules.Search.SearchQuery = "differentuniquecomparisoncontent";
            await modules.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("b.md", Assert.Single(modules.Search.Results).RelativePath);
            Assert.Equal(text, await File.ReadAllTextAsync(first));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private sealed class ComparisonNotifications : ISourceReconciler, ISourceReconciliationNotifications
    {
        public event Action<BackgroundReconciliationNotice>? BackgroundReconciled;
        public Action<BackgroundReconciliationNotice>? CaptureObservers() => BackgroundReconciled;
        public long? RequestCatchUp() => 1;
        public void Activate() { }
        public Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceReconciliationResult(SourceReconciliationDisposition.IndexFailed));
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateComparisonPinsMetadataAcrossTwoSourcesAndRevocationClearsIt(bool revokeDuringCompare)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var setup = await CreateGrantedWorkspaceAsync(root, "first-duplicate-source");
        var other = Directory.CreateDirectory(Path.Combine(root.Path, "second-duplicate-source")).FullName;
        const string text = "synthetic equal text";
        await File.WriteAllTextAsync(Path.Combine(setup.SourcePath, "same.md"), text);
        await File.WriteAllTextAsync(Path.Combine(other, "same.md"), text);
        var browser = new RecordingComparisonBrowser(revokeDuringCompare);
        var modules = WorkspaceViewModelFixture.Create(sourceBrowser: browser);
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager);
        try
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.Workspace.OpenWorkspaceAsync(setup.WorkspacePath);
            await modules.SourceManager.ImportFolderAsync(other);
            Assert.Equal(2, modules.SourceManager.Sources.Count);
            var firstGrant = modules.SourceManager.Sources.Single(g => g.SourceId == setup.Grant.SourceId);
            var secondGrant = modules.SourceManager.Sources.Single(g => g.SourceId != firstGrant.SourceId);
            modules.SourceManager.SelectedSource = firstGrant;
            await WaitForCandidateAsync(modules.Browser, "same.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            var vm = modules.Browser;
            var view = window.FindControl<DocumentView>("DocumentView")!.FindControl<SourceBrowserView>("SourceBrowserView")!;
            view.FindControl<Expander>("DuplicateComparisonPanel")!.IsExpanded = true;
            var pin = view.FindControl<Button>("PinComparisonFirstButton")!;
            var first = view.FindControl<ComboBox>("ComparisonFirstSelector")!;
            var second = view.FindControl<ComboBox>("ComparisonSecondSelector")!;
            first.SelectedItem = Assert.Single(vm.Candidates);
            Dispatcher.UIThread.RunJobs();
            Assert.True(pin.Command!.CanExecute(Unit.Default));
            Assert.Same(vm.PinComparisonFirstCommand, pin.Command);
            await vm.PinComparisonFirstCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.HasPinnedComparison);
            Assert.Contains(firstGrant.SourceId, vm.PinnedComparisonLabel, StringComparison.Ordinal);
            Assert.Empty(browser.Reads);

            modules.SourceManager.SelectedSource = secondGrant;
            await WaitForCandidateAsync(vm, "same.md");
            await WorkspaceWindowSmokeTests.WaitForDocumentIdleAsync(modules.Document);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasPinnedComparison);
            Assert.Empty(browser.Reads);
            second.SelectedItem = Assert.Single(vm.Candidates);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.CanCompareSelection);
            var compare = vm.CompareTextCommand.Execute().ToTask();
            if (revokeDuringCompare)
            {
                await browser.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                modules.Browser.OnSourceRevoked(firstGrant.SourceId);
                browser.Release.TrySetResult();
                await compare.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.False(vm.HasPinnedComparison);
                Assert.False(vm.CanCompareSelection);
                Assert.Empty(vm.ComparisonEvidence);
                Assert.Single(browser.Reads);
                Assert.False(modules.Workspace.Operations.IsBusy);
                return;
            }
            await compare.WaitAsync(TimeSpan.FromSeconds(10));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.ComparisonCopy.Identical, vm.ComparisonStatus);
            Assert.Contains(firstGrant.SourceId + " / same.md", vm.ComparisonEvidence, StringComparison.Ordinal);
            Assert.Contains(secondGrant.SourceId + " / same.md", vm.ComparisonEvidence, StringComparison.Ordinal);
            Assert.Contains(DocumentRevision.Compute(text), vm.ComparisonEvidence, StringComparison.Ordinal);
            Assert.DoesNotContain(setup.SourcePath, vm.ComparisonEvidence, StringComparison.Ordinal);
            Assert.DoesNotContain(other, vm.ComparisonEvidence, StringComparison.Ordinal);
            Assert.DoesNotContain(text, vm.ComparisonEvidence, StringComparison.Ordinal);
            Assert.Equal(4, browser.Reads.Count);
            Assert.Equal(2, browser.Reads.Count(r => r == setup.SourcePath));
            Assert.Equal(2, browser.Reads.Count(r => r == other));

            // The real browser revocation callback must clear a pinned grant even while another source is selected.
            modules.Browser.OnSourceRevoked(firstGrant.SourceId);
            Assert.False(vm.HasPinnedComparison);
            Assert.Empty(vm.PinnedComparisonLabel);
            Assert.Empty(vm.ComparisonEvidence);
            Assert.False(vm.CanCompareSelection);
        }
        finally
        {
            browser.Release.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    private sealed class RecordingComparisonBrowser(bool delayFirst) : IMarkdownSourceBrowser
    {
        private readonly MarkdownSourceScanner _inner = new();
        private int _calls;
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public System.Collections.Concurrent.ConcurrentQueue<string> Reads { get; } = new();
        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            _inner.ListAsync(root, cancellationToken);
        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            Reads.Enqueue(root);
            if (delayFirst && Interlocked.Increment(ref _calls) == 1)
            {
                FirstStarted.TrySetResult();
                await Release.Task.ConfigureAwait(false);
            }
            return await _inner.OpenAsync(root, candidate, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private sealed class DelayedDuplicateBrowser(string sourcePath) : IMarkdownSourceBrowser
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Reads { get; } = new();
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete,
                [new("a.md", 4), new("b.md", 4), new("c.md", 4)], SourcePath: sourcePath));

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            Reads.Enqueue(candidate.RelativePath);
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstStarted.TrySetResult();
                // Simulate a delayed adapter that cannot immediately stop after cancellation.
                await Release.Task.ConfigureAwait(false);
            }
            return new MarkdownDocument(candidate.RelativePath, "same");
        }
    }

    private static Task WaitForCandidateAsync(SourceBrowserViewModel browser, string relativePath)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SourceBrowserViewModel.Candidates) &&
                browser.Candidates.Any(candidate => candidate.RelativePath == relativePath)) ready.TrySetResult();
        }
        browser.PropertyChanged += Changed;
        if (browser.Candidates.Any(candidate => candidate.RelativePath == relativePath)) ready.TrySetResult();
        return AwaitAndDetachAsync(browser, ready, Changed);
    }

    private static Task WaitForListingStatusAsync(SourceBrowserViewModel browser, string status)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SourceBrowserViewModel.ListingStatus) && browser.ListingStatus == status)
                ready.TrySetResult();
        }
        browser.PropertyChanged += Changed;
        if (browser.ListingStatus == status) ready.TrySetResult();
        return AwaitAndDetachAsync(browser, ready, Changed);
    }

    private static Task WaitForOpeningStatusAsync(SourceBrowserViewModel browser, string status)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SourceBrowserViewModel.OpeningStatus) && browser.OpeningStatus == status)
                ready.TrySetResult();
        }
        browser.PropertyChanged += Changed;
        if (browser.OpeningStatus == status) ready.TrySetResult();
        return AwaitAndDetachAsync(browser, ready, Changed);
    }

    private static async Task AwaitAndDetachAsync(SourceBrowserViewModel browser, TaskCompletionSource ready,
        PropertyChangedEventHandler handler)
    {
        try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { browser.PropertyChanged -= handler; }
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        if (root is ContentControl { Content: Control content })
            foreach (var child in Descendants(content)) yield return child;
        if (root is Panel panel)
            foreach (var child in panel.Children.OfType<Control>())
                foreach (var nested in Descendants(child)) yield return nested;
        if (root is Decorator { Child: { } decoratorChild })
            foreach (var child in Descendants(decoratorChild)) yield return child;
    }

    private static string VisibleText(object? content) => content is Control control
        ? string.Join("\n", Descendants(control).OfType<TextBlock>().Select(block =>
            block.Text ?? string.Concat(block.Inlines?.Select(FlattenInline) ?? Enumerable.Empty<string>())))
        : content?.ToString() ?? string.Empty;

    private static string FlattenInline(Inline inline) => inline switch
    {
        Run run => run.Text ?? string.Empty,
        Span span => string.Concat(span.Inlines?.Select(FlattenInline) ?? Enumerable.Empty<string>()),
        LineBreak => "\n",
        _ => inline.ToString() ?? string.Empty
    };

    private static IEnumerable<Button> FindLinkButtons(MarkdownDocumentPresenter presenter) =>
        Descendants(Assert.IsAssignableFrom<Control>(presenter.Content)).OfType<TextBlock>()
            .SelectMany(block => block.Inlines?.OfType<InlineUIContainer>() ?? Enumerable.Empty<InlineUIContainer>())
            .Select(container => container.Child).OfType<Button>();

    private static void Click(Window window, Control target)
    {
        Layout(window);
        var topLevel = TopLevel.GetTopLevel(target) ?? throw new InvalidOperationException("The interactive target is detached from its window.");
        var focusManager = topLevel.FocusManager ?? throw new InvalidOperationException("The window has no focus manager.");
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        if (ReferenceEquals(target, focusManager.GetFocusedElement()))
        {
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        }
        else
        {
            var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Assert.True(point.HasValue, $"Pointer target bounds={target.Bounds}.");
            window.MouseMove(point!.Value, RawInputModifiers.None);
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Layout(Window window)
    {
        window.Measure(new Size(window.Bounds.Width, window.Bounds.Height));
        window.Arrange(new Rect(0, 0, window.Bounds.Width, window.Bounds.Height));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Render);
    }

    private static async Task AssertBookmarkActionsFitAndFollowKeyboardOrderAsync(Window window, BookmarkView view)
    {
        var documentView = window.FindControl<DocumentView>("DocumentView")!;
        var tabs = documentView.FindControl<TabControl>("WorkspaceTabs")!;
        Assert.Equal(2, tabs.SelectedIndex);
        var layoutView = new BookmarkView { ViewModel = view.ViewModel, DataContext = view.DataContext };
        var viewport = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = layoutView
        };
        var layoutWindow = new Window { Width = 560, Height = 400, Content = viewport };
        try
        {
            layoutWindow.Show();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Layout(layoutWindow);
            Assert.Same(view.ViewModel, layoutView.ViewModel);
            Assert.Same(layoutWindow, TopLevel.GetTopLevel(layoutView));
            Assert.Equal(560d, layoutWindow.Bounds.Width);
            Assert.Equal(400d, layoutWindow.Bounds.Height);
            Assert.True(viewport.Bounds.Width > 0 && viewport.Bounds.Height > 0);
            var buttons = new[]
            {
                layoutView.FindControl<Button>("SaveBookmarkButton")!,
                layoutView.FindControl<Button>("RefreshBookmarksButton")!,
                layoutView.FindControl<Button>("OpenBookmarkButton")!,
                layoutView.FindControl<Button>("RemoveBookmarkButton")!
            };
            foreach (var button in buttons)
            {
                Assert.True(button.IsEffectivelyVisible);
                await WaitForButtonEffectivelyEnabledAsync(button).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(button.IsEffectivelyEnabled, $"{button.Name} was not enabled after its command became ready.");
                Assert.True(button.Bounds.Width > 0 && button.Bounds.Height > 0);
                button.BringIntoView();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
                Layout(layoutWindow);
                var origin = Assert.IsType<Point>(button.TranslatePoint(new Point(0, 0), viewport));
                Assert.True(origin.X >= -0.5 && origin.X + button.Bounds.Width <= viewport.Bounds.Width + 0.5,
                    $"{button.Name} extends past the viewport: {origin}, {button.Bounds}, {viewport.Bounds}.");
                Assert.True(origin.Y >= -0.5 && origin.Y + button.Bounds.Height <= viewport.Bounds.Height + 0.5,
                    $"{button.Name} cannot be brought into the viewport: {origin}, {button.Bounds}, {viewport.Bounds}.");
            }

            var list = layoutView.FindControl<ListBox>("BookmarkList")!;
            Assert.True(list.IsEffectivelyVisible);
            buttons[0].Focus(NavigationMethod.Tab, KeyModifiers.None);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(buttons[0].IsFocused);
            layoutWindow.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(buttons[1].IsFocused);
            layoutWindow.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(list.Focusable && list.IsTabStop,
                $"The bookmark list must remain keyboard reachable (Focusable={list.Focusable}, IsTabStop={list.IsTabStop}).");
            Assert.True(list.IsFocused,
                $"Expected focus on the bookmark list, got {layoutWindow.FocusManager?.GetFocusedElement()?.GetType().Name}.");
            layoutWindow.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(buttons[2].IsFocused);
            layoutWindow.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(buttons[3].IsFocused);
            layoutWindow.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
            Assert.True(buttons[2].IsFocused);
        }
        finally
        {
            layoutWindow.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    private static async Task WaitForBookmarkAsync(BookmarkViewModel bookmarks, string relativePath)
    {
        if (bookmarks.Items.Any(item => item.RelativePath == relativePath)) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler? handler = null;
        handler = (_, args) =>
        {
            if (args.PropertyName == nameof(BookmarkViewModel.BookmarkLabels) &&
                bookmarks.Items.Any(item => item.RelativePath == relativePath)) completion.TrySetResult();
        };
        bookmarks.PropertyChanged += handler;
        try
        {
            if (bookmarks.Items.Any(item => item.RelativePath == relativePath)) completion.TrySetResult();
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { bookmarks.PropertyChanged -= handler; }
    }

    private static async Task WaitForBookmarkStatusAsync(BookmarkViewModel bookmarks, string expectedStatus)
    {
        if (bookmarks.Status == expectedStatus) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler? handler = null;
        handler = (_, args) =>
        {
            if (args.PropertyName == nameof(BookmarkViewModel.Status) && bookmarks.Status == expectedStatus)
                completion.TrySetResult();
        };
        bookmarks.PropertyChanged += handler;
        try
        {
            if (bookmarks.Status == expectedStatus) completion.TrySetResult();
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { bookmarks.PropertyChanged -= handler; }
    }

    private static void AssertBookmarkStatusRemainsVisible(
        (DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
            SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) modules,
        BookmarkView view, TabControl tabs, string germanStatus, string englishStatus)
    {
        var statusText = view.FindControl<TextBlock>("BookmarkStatus")!;
        Assert.Equal(germanStatus, modules.Bookmarks.Status);
        Assert.Equal(germanStatus, statusText.Text);
        modules.Workspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(englishStatus, statusText.Text);
        modules.Workspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(germanStatus, statusText.Text);
        tabs.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        tabs.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(germanStatus, modules.Bookmarks.Status);
        Assert.Equal(germanStatus, statusText.Text);
    }

    private static void AssertBookmarkStatusLanguagesWithoutOpening(
        (DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
            SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) modules,
        BookmarkView view, string germanStatus, string englishStatus, BookmarkReference selectedBookmark)
    {
        var statusText = view.FindControl<TextBlock>("BookmarkStatus")!;
        Assert.Same(selectedBookmark, modules.Bookmarks.SelectedBookmark);
        Assert.Equal(germanStatus, modules.Bookmarks.Status);
        Assert.Equal(germanStatus, statusText.Text);

        modules.Workspace.Language = UiLanguage.English;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(englishStatus, statusText.Text);
        Assert.Same(selectedBookmark, modules.Bookmarks.SelectedBookmark);

        modules.Workspace.Language = UiLanguage.Deutsch;
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(germanStatus, statusText.Text);
        Assert.Same(selectedBookmark, modules.Bookmarks.SelectedBookmark);
    }

    private static async Task AssertBookmarkFailureClearedAsync(
        (DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
            SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) modules,
        Button openBookmarkButton, MarkdownDocumentPresenter presenter, string expectedStatus, Func<Task> changeTarget)
    {
        await changeTarget();
        await OpenBookmarkThroughBoundButtonAsync(openBookmarkButton, modules.Bookmarks);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.Equal(expectedStatus, modules.Bookmarks.Status);
        Assert.Null(modules.Document.SelectedDocument);
        Assert.Null(presenter.Document);
        Assert.DoesNotContain("original synthetic bookmark content", VisibleText(presenter.Content));
    }

    private static async Task OpenBookmarkThroughBoundButtonAsync(Button button, BookmarkViewModel bookmarks)
    {
        Assert.Same(bookmarks.OpenCommand, button.Command);
        Assert.Null(button.CommandParameter);
        await WaitForButtonEffectivelyEnabledAsync(button).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(button.Command!.CanExecute(button.CommandParameter));
        await ((ReactiveCommand<Unit, Unit>)button.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task WaitForDocumentAsync(DocumentViewModel document, string path, string content)
    {
        if (document.SelectedDocument is { } current && current.RelativePath == path && current.Content == content)
            return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(DocumentViewModel.SelectedDocument) &&
                document.SelectedDocument is { } selected && selected.RelativePath == path && selected.Content == content)
            {
                completion.TrySetResult();
            }
        };
        document.PropertyChanged += handler;
        try
        {
            if (document.SelectedDocument is { } updated && updated.RelativePath == path && updated.Content == content)
                completion.TrySetResult();
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { document.PropertyChanged -= handler; }
    }

    private static Task WaitForPresentedDocumentAsync(MarkdownDocumentPresenter presenter, MarkdownDocument expected) =>
        ReferenceEquals(presenter.Document, expected)
            ? Task.CompletedTask
            : presenter.GetObservable(MarkdownDocumentPresenter.DocumentProperty)
                .Where(document => ReferenceEquals(document, expected))
                .FirstAsync()
                .ToTask();

    private static Task WaitForButtonEffectivelyEnabledAsync(Button button) =>
        button.IsEffectivelyEnabled
            ? Task.CompletedTask
            : button.WhenAnyValue(control => control.IsEffectivelyEnabled)
                .FirstAsync(isEnabled => isEnabled)
                .ToTask();

    private static Task WaitForOperationIdleAfterBusyAsync(WorkspaceViewModel workspace)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wasBusy = false;
        IDisposable? subscription = null;
        subscription = workspace.Operations.WhenAnyValue(owner => owner.IsBusy).Subscribe(isBusy =>
        {
            if (isBusy) wasBusy = true;
            else if (wasBusy) completion.TrySetResult();
        });
        return DisposeWhenCompleteAsync(completion.Task, subscription);
    }

    private static Task WaitForCommandIdleAfterBusyAsync(IObservable<bool> isExecuting)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wasBusy = false;
        IDisposable? subscription = null;
        subscription = isExecuting.Subscribe(isExecutingNow =>
        {
            if (isExecutingNow) wasBusy = true;
            else if (wasBusy) completion.TrySetResult();
        });
        return DisposeWhenCompleteAsync(completion.Task, subscription);
    }

    private static async Task DisposeWhenCompleteAsync(Task task, IDisposable subscription)
    {
        try { await task; }
        finally { subscription.Dispose(); }
    }

    private sealed class RelativeLinkBrowser(string sourcePath) : IMarkdownSourceBrowser
    {
        private static readonly MarkdownDocumentCandidate[] Documents =
        [
            new("docs/index.md", 1), new("docs/guide.md", 1), new("guide.md", 1)
        ];
        public List<string> OpenedPaths { get; } = [];
        private readonly TaskCompletionSource<MarkdownDocument?> _delayedOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<MarkdownDocument?> _delayedBackOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _blockNextRootOpen;
        private int _blockNextIndexOpen;
        private int _blockNextList;
        private readonly TaskCompletionSource _listingRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool HideRootGuide { get; set; }
        public TaskCompletionSource DelayedOpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DelayedBackOpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ListingStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockNextListing() => Interlocked.Exchange(ref _blockNextList, 1);
        public void ReleaseListing() => _listingRelease.TrySetResult();
        public void BlockNextRootOpen() => Interlocked.Exchange(ref _blockNextRootOpen, 1);
        public void BlockNextIndexOpen() => Interlocked.Exchange(ref _blockNextIndexOpen, 1);
        public void ReleaseDelayedOpen(MarkdownDocument document) => _delayedOpen.TrySetResult(document);
        public void ReleaseDelayedBackOpen(MarkdownDocument document) => _delayedBackOpen.TrySetResult(document);
        public async Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            if (!SourcePathRules.SamePath(root, sourcePath))
                return new MarkdownDocumentListResult(ScanStatus.Failed, [], "wrong-source", root);
            if (Interlocked.Exchange(ref _blockNextList, 0) == 1)
            {
                ListingStarted.TrySetResult();
                await _listingRelease.Task.ConfigureAwait(false);
            }
            return new MarkdownDocumentListResult(ScanStatus.Complete,
                HideRootGuide ? Documents.Where(item => item.RelativePath != "guide.md").ToArray() : Documents,
                SourcePath: sourcePath);
        }
        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            OpenedPaths.Add(candidate.RelativePath);
            if (candidate.RelativePath == "docs/index.md" && Interlocked.Exchange(ref _blockNextIndexOpen, 0) == 1)
            {
                DelayedBackOpenStarted.TrySetResult();
                return _delayedBackOpen.Task;
            }
            if (candidate.RelativePath == "guide.md" && Interlocked.Exchange(ref _blockNextRootOpen, 0) == 1)
            {
                DelayedOpenStarted.TrySetResult();
                return _delayedOpen.Task;
            }
            var content = candidate.RelativePath switch
            {
                "docs/index.md" => "[Root guide](../guide.md)",
                "guide.md" => "[Nested guide](docs/guide.md)",
                _ => "nested guide"
            };
            return Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, content));
        }
    }

    private sealed class TreeProjectionBrowser(string sourcePath, int count) : IMarkdownSourceBrowser
    {
        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            if (!SourcePathRules.SamePath(root, sourcePath))
                return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Failed, [], "wrong-source", root));
            var candidates = Enumerable.Range(0, count)
                .Select(index => new MarkdownDocumentCandidate($"docs/document-{index:D4}.md", index))
                .ToArray();
            return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Incomplete, candidates,
                "file-count-limit", sourcePath));
        }

        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<MarkdownDocument?>(SourcePathRules.SamePath(root, sourcePath)
                ? new MarkdownDocument(candidate.RelativePath, "synthetic tree preview")
                : null);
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

    private sealed class RefreshingBrowser(string sourcePath) : IMarkdownSourceBrowser
    {
        private readonly TaskCompletionSource<MarkdownDocumentListResult> _refresh =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _listCalls;
        public TaskCompletionSource RefreshStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            if (!SourcePathRules.SamePath(root, sourcePath))
                return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Failed, [], "wrong-source", root));
            if (Interlocked.Increment(ref _listCalls) == 1)
                return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete,
                    [new MarkdownDocumentCandidate("old.md", 7)], SourcePath: sourcePath));
            RefreshStarted.TrySetResult();
            return _refresh.Task; // Deliberately noncooperative: selection must not invalidate list generation.
        }

        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, "preview"));

        public void ReleaseRefresh(MarkdownDocumentListResult result) => _refresh.TrySetResult(result);
    }

    private static async Task<(string WorkspacePath, string SourcePath, SourceGrant Grant)> CreateGrantedWorkspaceAsync(
        TemporaryDirectory root, string sourceDirectory)
    {
        var workspacePath = Path.Combine(root.Path, "workspace");
        var sourcePath = Path.Combine(root.Path, sourceDirectory);
        Directory.CreateDirectory(workspacePath);
        Directory.CreateDirectory(sourcePath);
        var identity = await new WorkspaceIdentityResolver().ResolveAsync(workspacePath, CancellationToken.None);
        var grant = new SourceGrant(WorkspaceId.Create().Value, sourcePath, true);
        var session = await WorkspaceStore.OpenAsync(workspacePath, identity.Id);
        await ((ISourceGrantStore)session).GrantSourceAsync(session.Id, grant.SourceId, grant.Root, CancellationToken.None);
        return (workspacePath, sourcePath, grant);
    }

    private sealed class BlockedFirstDocumentBrowser(string sourcePath) : IMarkdownSourceBrowser
    {
        private readonly TaskCompletionSource<MarkdownDocument?> _firstOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _firstOpenCalls;
        private int _listCalls;
        public TaskCompletionSource FirstOpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ListCalls => Volatile.Read(ref _listCalls);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _listCalls);
            return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Incomplete,
                [new MarkdownDocumentCandidate("first.md", 5), new MarkdownDocumentCandidate("second.md", 6)],
                "file-count-limit", sourcePath));
        }

        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            if (candidate.RelativePath == "first.md" && Interlocked.Increment(ref _firstOpenCalls) == 1)
            {
                FirstOpenStarted.TrySetResult();
                return _firstOpen.Task; // deliberately ignores cancellation; selection generation is the commit guard
            }
            return Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath,
                candidate.RelativePath == "second.md" ? "current second document" : "current first document"));
        }

        public void ReleaseFirstOpen(MarkdownDocument document) => _firstOpen.TrySetResult(document);
    }

    private sealed class DelayedMarkdownSourceBrowser(IMarkdownSourceBrowser inner) : IMarkdownSourceBrowser
    {
        private OpenGate? _nextOpenGate;
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource OpenFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            inner.ListAsync(root, cancellationToken);

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            var document = await inner.OpenAsync(root, candidate, cancellationToken);
            var gate = Interlocked.Exchange(ref _nextOpenGate, null);
            if (gate is null) return document;
            OpenStarted.TrySetResult();
            await gate.WaitAsync(); // deliberately non-cooperative so the Core use case must recheck the grant
            OpenFinished.TrySetResult();
            return document;
        }

        public OpenGate BlockNextOpen(TimeSpan? waitTimeout = null)
        {
            var gate = new OpenGate(waitTimeout ?? TimeSpan.FromSeconds(10));
            if (Interlocked.CompareExchange(ref _nextOpenGate, gate, null) is not null)
                throw new InvalidOperationException("A delayed browser open is already armed.");
            return gate;
        }

        public sealed class OpenGate(TimeSpan waitTimeout)
        {
            private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public void Release() => _release.TrySetResult();
            public Task WaitAsync() => _release.Task.WaitAsync(waitTimeout);
        }
    }

    private sealed class GatedOutputScheduler(IScheduler inner) : IScheduler
    {
        private readonly object _gate = new();
        private readonly Queue<Action> _pending = new();
        private bool _hold;
        private int _executing;

        public bool IsExecuting => Volatile.Read(ref _executing) != 0;
        public DateTimeOffset Now => inner.Now;

        public bool Hold
        {
            set { lock (_gate) _hold = value; }
        }

        public void RecordExecution(bool isExecuting) =>
            Volatile.Write(ref _executing, isExecuting ? 1 : 0);

        public IDisposable Schedule<TState>(TState state,
            Func<IScheduler, TState, IDisposable> action)
        {
            lock (_gate)
            {
                if (_hold)
                {
                    var delayed = new SerialDisposable();
                    _pending.Enqueue(() =>
                    {
                        if (!delayed.IsDisposed) delayed.Disposable = inner.Schedule(state, action);
                    });
                    return delayed;
                }
            }

            return inner.Schedule(state, action);
        }

        public IDisposable Schedule<TState>(TState state, TimeSpan dueTime,
            Func<IScheduler, TState, IDisposable> action) => inner.Schedule(state, dueTime, action);

        public IDisposable Schedule<TState>(TState state, DateTimeOffset dueTime,
            Func<IScheduler, TState, IDisposable> action) => inner.Schedule(state, dueTime, action);

        public void Resume()
        {
            Action[] pending;
            lock (_gate)
            {
                _hold = false;
                pending = _pending.ToArray();
                _pending.Clear();
            }

            foreach (var action in pending) action();
        }
    }

    private sealed class GatedUiDispatcher(IUiDispatcher inner) : IUiDispatcher
    {
        private readonly TaskCompletionSource _publicationApplied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releasePublication = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private INotifyPropertyChanged? _publicationSource;
        private string? _publicationProperty;
        private Func<bool>? _isExpectedPublication;
        private int _holdPublication;

        public Task PublicationApplied => _publicationApplied.Task;
        public bool CheckAccess() => inner.CheckAccess();
        public void Post(Action action) => inner.Post(action);
        public Task<T> InvokeAsync<T>(Func<T> action) => inner.InvokeAsync(action);

        public Task InvokeAsync(Action action) =>
            Volatile.Read(ref _holdPublication) == 1
                ? InvokeAndHoldPublicationCompletionAsync(action)
                : inner.InvokeAsync(action);

        public void HoldCandidatePublicationCompletion(SourceBrowserViewModel browser, string expectedRelativePath)
        {
            ArgumentNullException.ThrowIfNull(browser);
            ArgumentNullException.ThrowIfNull(expectedRelativePath);
            Arm(browser, nameof(SourceBrowserViewModel.Candidates),
                () => browser.Candidates.Any(candidate => candidate.RelativePath == expectedRelativePath));
        }

        public void HoldDocumentPublicationCompletion(DocumentViewModel document, string expectedRelativePath)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(expectedRelativePath);
            Arm(document, nameof(DocumentViewModel.SelectedDocument),
                () => document.SelectedDocument?.RelativePath == expectedRelativePath);
        }
        public void ReleasePublication() => _releasePublication.TrySetResult();

        private void Arm(INotifyPropertyChanged source, string property, Func<bool> isExpectedPublication)
        {
            _publicationSource = source;
            _publicationProperty = property;
            _isExpectedPublication = isExpectedPublication;
            Interlocked.Exchange(ref _holdPublication, 1);
        }

        private async Task InvokeAndHoldPublicationCompletionAsync(Action action)
        {
            var expectedPublicationByThisAction = 0;
            PropertyChangedEventHandler handler = (_, args) =>
            {
                if (args.PropertyName == _publicationProperty && _isExpectedPublication!())
                    Interlocked.Exchange(ref expectedPublicationByThisAction, 1);
            };
            await inner.InvokeAsync(() =>
            {
                _publicationSource!.PropertyChanged += handler;
                try { action(); }
                finally { _publicationSource.PropertyChanged -= handler; }
            });
            if (Interlocked.Exchange(ref expectedPublicationByThisAction, 0) == 1 &&
                Interlocked.CompareExchange(ref _holdPublication, 0, 1) == 1)
            {
                _publicationApplied.TrySetResult();
                await _releasePublication.Task;
            }
        }
    }

    private sealed class SwitchableAvailabilityBrowser(string sourcePath) : IMarkdownSourceBrowser
    {
        public bool ReturnUnavailable { get; set; }

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            Task.FromResult(ReturnUnavailable
                ? new MarkdownDocumentListResult(ScanStatus.Unreachable, [], "source-unreachable", sourcePath)
                : new MarkdownDocumentListResult(ScanStatus.Complete, [new MarkdownDocumentCandidate("selected.md", 30)], SourcePath: sourcePath));

        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, "source preview before revoke"));
    }

    private sealed class CancellationAwareDocumentBrowser(string sourcePath) : IMarkdownSourceBrowser
    {
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<MarkdownDocument?> _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete,
                [new MarkdownDocumentCandidate("cancel.md", 12)], SourcePath: sourcePath));

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            OpenStarted.TrySetResult();
            return await _open.Task.WaitAsync(cancellationToken);
        }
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

    private static void SelectCandidate(TreeView tree, SourceBrowserViewModel browser, MarkdownDocumentCandidate candidate)
    {
        var node = FindNode(browser.TreeRoots, candidate);
        Assert.NotNull(node);
        tree.SelectedItem = node;
    }

    private static SourceBrowserTreeNode? FindNode(IEnumerable<SourceBrowserTreeNode> nodes, MarkdownDocumentCandidate candidate)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node.Candidate, candidate)) return node;
            var child = FindNode(node.Children, candidate);
            if (child is not null) return child;
        }
        return null;
    }
}
