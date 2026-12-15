using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
    public async Task DisplayedBacklinkCommandOpensThroughSourceBrowser()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, sourcePath) = await OpenSearchHitAsync(root);
        var backlinkWindow = CreateBacklinkWindow(modules);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            Assert.Equal("origin.md", backlink.RelativePath);
            var button = FindBacklinkButton(backlinkWindow, backlink);
            Assert.True(button.IsEffectivelyVisible);
            Assert.True(button.Bounds.Width > 0 && button.Bounds.Height > 0);
            Assert.Same(modules.Document.OpenBacklinkCommand, button.Command);
            Assert.Same(backlink, button.CommandParameter);
            Assert.True(button.Command!.CanExecute(button.CommandParameter));
            var opened = WaitForSelectedDocumentAsync(modules.Document, "origin.md", "[target](target.md)");
            Click(backlinkWindow, button);
            await opened.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("origin.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("[target](target.md)", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            backlinkWindow.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task MissingBacklinkCommandBindingInSyntheticViewDoesNotOpen()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var (modules, window, _) = await OpenSearchHitAsync(root);
        var backlinkWindow = CreateBacklinkWindow(modules);
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            var button = FindBacklinkButton(backlinkWindow, backlink);
            button.Command = null;
            Assert.Null(button.Command);
            Assert.Same(backlink, button.CommandParameter);

            Click(backlinkWindow, button);
            Assert.Equal("target.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("unique backlink navigation phrase", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            backlinkWindow.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task CancelledBacklinkOpenDoesNotProjectTarget()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var root = new TemporaryDirectory();
        var browser = new DelayedOriginBrowser();
        var (modules, window, _) = await OpenSearchHitAsync(root, browser);
        using var cancellation = new CancellationTokenSource();
        try
        {
            var backlink = Assert.Single(modules.Document.Backlinks);
            cancellation.Cancel();
            browser.ReleaseOpen.TrySetResult();
            await modules.Document.OpenBacklinkAsync(backlink, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0, browser.OriginOpenCalls);
            Assert.Equal("target.md", modules.Document.SelectedDocument?.RelativePath);
            Assert.Equal("unique backlink navigation phrase", modules.Document.SelectedDocument?.Content);
        }
        finally
        {
            browser.ReleaseOpen.TrySetResult();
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
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "origin.md"), "[target](foobar.md)");

            await modules.Document.OpenBacklinkCommand.Execute(backlink).ToTask().WaitAsync(TimeSpan.FromSeconds(5));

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
            var backlink = Assert.Single(modules.Document.Backlinks);
            var opening = modules.Document.OpenBacklinkCommand.Execute(backlink).ToTask();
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
        window.Activate();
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
        return (modules, window, sourcePath);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private static Task WaitForSelectedDocumentAsync(DocumentViewModel document, string relativePath, string content)
    {
        if (document.SelectedDocument is { } current && current.RelativePath == relativePath && current.Content == content)
            return Task.CompletedTask;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DocumentViewModel.SelectedDocument) &&
                document.SelectedDocument is { } selected && selected.RelativePath == relativePath && selected.Content == content)
                ready.TrySetResult();
        }
        document.PropertyChanged += Changed;
        if (document.SelectedDocument is { } afterSubscribe && afterSubscribe.RelativePath == relativePath && afterSubscribe.Content == content)
            ready.TrySetResult();
        return AwaitAndDetachAsync();

        async Task AwaitAndDetachAsync()
        {
            try { await ready.Task; }
            finally { document.PropertyChanged -= Changed; }
        }
    }

    private static void Click(Window window, Control target)
    {
        Layout(window);
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        var focusManager = TopLevel.GetTopLevel(target)?.FocusManager;
        if (ReferenceEquals(target, focusManager?.GetFocusedElement()))
        {
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        }
        else
        {
            var point = target.TranslatePoint(new Avalonia.Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Assert.True(point.HasValue);
            window.MouseMove(point!.Value, RawInputModifiers.None);
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Layout(Window window)
    {
        var size = new Avalonia.Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Avalonia.Rect(0, 0, size.Width, size.Height));
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Render);
    }

    private static Button FindBacklinkButton(Window window, MarkdownBacklink backlink)
    {
        var documentView = Assert.IsType<DocumentView>(window.Content);
        var backlinksList = documentView.FindControl<ItemsControl>("BacklinksList")!;
        var viewModel = documentView.ViewModel;
        var viewBacklinks = viewModel?.Backlinks ?? Array.Empty<MarkdownBacklink>();
        var itemHost = documentView.GetVisualDescendants().OfType<StackPanel>()
            .Single(panel => panel.Children.Contains(backlinksList));
        var viewSize = new Avalonia.Size(window.Width, window.Height - 100);
        documentView.Measure(viewSize);
        documentView.Arrange(new Avalonia.Rect(0, 0, viewSize.Width, viewSize.Height));
        Layout(window);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        backlinksList.ApplyTemplate();
        Layout(window);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);

        var sourceItemCount = 0;
        var sourceHasExpectedReference = false;
        if (backlinksList.ItemsSource is System.Collections.IEnumerable sourceItems)
        {
            foreach (var item in sourceItems)
            {
                sourceItemCount++;
                sourceHasExpectedReference |= ReferenceEquals(item, backlink);
            }
        }
        var listHasExpectedReference = Enumerable.Range(0, backlinksList.Items.Count)
            .Any(index => ReferenceEquals(backlinksList.Items[index], backlink));
        var containerAtZero = backlinksList.Items.Count > 0 ? backlinksList.ContainerFromIndex(0) : null;
        var containerForExpected = backlinksList.ContainerFromItem(backlink);
        var diagnostic = $"Stage 1 DataContext: exact-view-model={ReferenceEquals(documentView.DataContext, viewModel)}, " +
            $"view-model-set={viewModel is not null}, view-backlinks={viewBacklinks.Count}, " +
            $"has-backlinks={viewModel?.HasBacklinks}; Stage 2 ItemsSource: type={backlinksList.ItemsSource?.GetType().FullName ?? "<null>"}, " +
            $"source-count={sourceItemCount}, source-contains-exact-object={sourceHasExpectedReference}, " +
            $"ItemsView-count={backlinksList.Items.Count}, ItemsView-contains-exact-object={listHasExpectedReference}; " +
            $"Stage 3 after layout: host-visible={itemHost.IsEffectivelyVisible}, list-visible={backlinksList.IsEffectivelyVisible}, " +
            $"list-bounds={backlinksList.Bounds}, presenters={backlinksList.GetVisualDescendants().OfType<ItemsPresenter>().Count()}, " +
            $"first-container={containerAtZero?.GetType().FullName ?? "<null>"}, " +
            $"expected-container={containerForExpected?.GetType().FullName ?? "<null>"}";

        Assert.True(containerForExpected is not null, diagnostic);
        Assert.Same(backlink, containerForExpected!.DataContext);
        return Assert.Single(containerForExpected.GetVisualDescendants().OfType<Button>());
    }

    private static Window CreateBacklinkWindow(
        (DocumentViewModel Document, SourceBrowserViewModel Browser, SearchViewModel Search,
            SourceManagerViewModel SourceManager, WorkspaceViewModel Workspace, BookmarkViewModel Bookmarks) modules)
    {
        var view = new DocumentView
        {
            ViewModel = modules.Document,
            DataContext = modules.Document,
            Search = modules.Search
        };
        var sourceBrowser = view.FindControl<SourceBrowserView>("SourceBrowserView")!;
        sourceBrowser.ViewModel = modules.Browser;
        sourceBrowser.DataContext = modules.Browser;
        var bookmarks = view.FindControl<BookmarkView>("BookmarkView")!;
        bookmarks.ViewModel = modules.Bookmarks;
        bookmarks.DataContext = modules.Bookmarks;
        var window = new Window { Width = 1100, Height = 800, Content = view };
        window.Show();
        window.Activate();
        Layout(window);
        Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        Layout(window);
        return window;
    }

    private sealed class DelayedOriginBrowser : IMarkdownSourceBrowser
    {
        private readonly MarkdownSourceScanner _inner = new();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _originOpenCalls;
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseOpen => _release;
        public int OriginOpenCalls => Volatile.Read(ref _originOpenCalls);

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
            _inner.ListAsync(root, cancellationToken);

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            if (candidate.RelativePath == "origin.md") Interlocked.Increment(ref _originOpenCalls);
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
