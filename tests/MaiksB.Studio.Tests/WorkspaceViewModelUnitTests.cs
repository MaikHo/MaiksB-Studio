using MaiksB.Studio.Infrastructure.Sources;
using System.Reactive;
using System.Reactive.Threading.Tasks;
using ReactiveUI.Reactive;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceViewModelUnitTests
{
    private static bool CanExecute(System.Windows.Input.ICommand command) => command.CanExecute(Unit.Default);

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task WorkspaceModuleOwnsExplicitSelectionAndPublishesPreparedOwner()
    {
        using var workspaceRoot = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        var grant = new SourceGrant("workspace-source", sourceRoot.Path, true);
        FakeWorkspaceSession? openedSession = null;
        var sessions = new RoutingSessionFactory((_, id) =>
        {
            openedSession = new FakeWorkspaceSession(id.Value, [grant]);
            return openedSession;
        });
        var modules = WorkspaceViewModelFixture.Create(sessionFactory: sessions,
            resourcesFactory: new EmptyWorkspaceResourcesFactory(), uiDispatcher: new InlineUiDispatcher());

        Assert.Null(modules.Workspace.WorkspacePath);
        Assert.False(modules.Workspace.IsWorkspaceOpen);
        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Path.GetFullPath(workspaceRoot.Path), modules.Workspace.WorkspacePath);
        Assert.Equal(Path.GetFileName(Path.GetFullPath(workspaceRoot.Path)), modules.Workspace.WorkspaceHeader);
        Assert.True(modules.Workspace.IsWorkspaceOpen);
        Assert.Equal(modules.Workspace.WorkspacePath, modules.Workspace.WorkspacePath);
        var searchCalls = 0;
        openedSession!.Search = (_, _, _, _) =>
        {
            searchCalls++;
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        };
        ActivateWindowOperations(modules.Workspace);
        await Execute(modules.Search.SearchCommand);
        Assert.Equal(1, searchCalls);
        DeactivateWindowOperations(modules.Workspace);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public void SelectedDocumentIsUINeutralReactiveState()
    {
        var viewModelModules = WorkspaceViewModelFixture.Create(uiDispatcher: new InlineUiDispatcher());
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        var document = new MarkdownDocument("note.md", "# Preview");

        viewModel.SelectedDocument = document;

        Assert.Same(document, viewModel.SelectedDocument);
        Assert.Contains(nameof(DocumentViewModel.SelectedDocument), notifications);
        Assert.DoesNotContain(notifications, name => name?.Contains("Control", StringComparison.Ordinal) == true);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task DocumentModuleOpensOnlyTheSelectedRevisionThroughFakeWorkspacePorts()
    {
        using var workspaceRoot = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        var grant = new SourceGrant("unit-source", Path.GetFullPath(sourceRoot.Path), true);
        FakeWorkspaceSession? session = null;
        var sessionFactory = new RoutingSessionFactory((_, id) => session = new FakeWorkspaceSession(id.Value, [grant]));
        var document = new MarkdownDocument("note.md", "exact preview");
        var scanner = new QueueMarkdownScanner(
            new MarkdownScanResult(ScanStatus.Complete, [document], SourcePath: Path.GetFullPath(sourceRoot.Path)),
            new MarkdownScanResult(ScanStatus.Complete, [document with { Content = "changed after indexing" }],
                SourcePath: Path.GetFullPath(sourceRoot.Path)));
        var modules = WorkspaceViewModelFixture.Create(scanner: scanner, openHitScanner: scanner,
            sessionFactory: sessionFactory, resourcesFactory: new EmptyWorkspaceResourcesFactory(),
            uiDispatcher: new InlineUiDispatcher());
        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path, cancellationToken: TestContext.Current.CancellationToken);
        ActivateWindowOperations(modules.Workspace);

        var hit = new SearchHit(session!.Id, grant.SourceId, document.RelativePath,
            DocumentRevision.Compute(document.Content), "untrusted snippet");
        modules.Search.SelectedHit = hit;

        Assert.True(CanExecute(modules.Document.OpenResultCommand));
        await ExecuteHit(modules.Document.OpenResultCommand, hit);

        Assert.Equal(document, modules.Document.SelectedDocument);
        Assert.Equal(document, Assert.Single(modules.Document.Scan!.Documents));
        Assert.Equal(Path.GetFullPath(sourceRoot.Path), modules.Document.Scan.SourcePath);
        Assert.Equal(1, scanner.Calls);

        var staleHit = hit with { Revision = DocumentRevision.Compute("older indexed content") };
        modules.Search.SelectedHit = staleHit;
        await ExecuteHit(modules.Document.OpenResultCommand, staleHit);
        Assert.Same(document, modules.Document.SelectedDocument);
        Assert.Equal(2, scanner.Calls);
        Assert.Equal(0, session.WriteCalls);
        DeactivateWindowOperations(modules.Workspace);
        await modules.SourceManager.DisposeWatchersAsync();
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task ReadOnlyImportPublishesFakeScanPreviewWithoutOpeningOrWritingWorkspace()
    {
        using var source = new TemporaryDirectory();
        var document = new MarkdownDocument("note.md", "read-only preview");
        var scanner = new QueueMarkdownScanner(new MarkdownScanResult(ScanStatus.Complete, [document],
            SourcePath: Path.GetFullPath(source.Path)));
        var sessions = new NeverOpenSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: scanner, sessionFactory: sessions,
            uiDispatcher: new InlineUiDispatcher());
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;

        await viewModelSources.ImportFolderAsync(source.Path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ScanStatus.Complete, viewModel.Scan?.Status);
        Assert.Equal(document, Assert.Single(viewModel.Scan!.Documents));
        Assert.Equal(string.Format(viewModel.Copy.ScanComplete, 1), viewModel.ScanSummary);
        Assert.Null(viewModelWorkspace.WorkspacePath);
        Assert.Empty(viewModelSources.Sources);
        Assert.Equal(1, scanner.Calls);
        Assert.Equal(0, sessions.OpenCalls);
        Assert.Equal(0, sessions.WriteCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task ReadOnlyImportKeepsUnreachableOutcomeDistinctAndDoesNotOpenWorkspace()
    {
        using var source = new TemporaryDirectory();
        var scanner = new QueueMarkdownScanner(new MarkdownScanResult(ScanStatus.Unreachable, []));
        var sessions = new NeverOpenSessionFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(scanner: scanner, sessionFactory: sessions,
            uiDispatcher: new InlineUiDispatcher());
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;

        await viewModelSources.ImportFolderAsync(source.Path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ScanStatus.Unreachable, viewModel.Scan?.Status);
        Assert.Equal(viewModel.Copy.ScanUnreachable, viewModel.ScanSummary);
        Assert.Empty(viewModelSources.Sources);
        Assert.Equal(1, scanner.Calls);
        Assert.Equal(0, sessions.OpenCalls);
        Assert.Equal(0, sessions.WriteCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task SourceManagerCommandsFollowTheSelectedVisibleGrant()
    {
        using var workspaceRoot = new TemporaryDirectory();
        using var sourceRoot = new TemporaryDirectory();
        var grant = new SourceGrant("source-selection", sourceRoot.Path, true);
        var sessions = new RoutingSessionFactory((_, id) => new FakeWorkspaceSession(id.Value, [grant]));
        var modules = WorkspaceViewModelFixture.Create(sessionFactory: sessions,
            resourcesFactory: new EmptyWorkspaceResourcesFactory(), uiDispatcher: new InlineUiDispatcher());

        Assert.True(CanExecute(modules.SourceManager.ImportSourceCommand));
        Assert.False(CanExecute(modules.SourceManager.ReindexCommand));
        Assert.False(CanExecute(modules.SourceManager.RevokeCommand));
        Assert.False(CanExecute(modules.SourceManager.RetryRevocationCleanupCommand));

        await modules.Workspace.OpenWorkspaceAsync(workspaceRoot.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Same(grant, Assert.Single(modules.SourceManager.Sources));
        Assert.False(CanExecute(modules.SourceManager.ReindexCommand));
        modules.SourceManager.SelectedSource = grant;

        Assert.True(CanExecute(modules.SourceManager.ReindexCommand));
        Assert.True(CanExecute(modules.SourceManager.RevokeCommand));
        Assert.False(CanExecute(modules.SourceManager.RetryRevocationCleanupCommand));
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task SearchQueuedForUiIsDiscardedAfterLifecycleAndWorkspaceChange()
    {
        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var sourceA = new TemporaryDirectory();
        using var sourceB = new TemporaryDirectory();
        var sourceGrantA = new SourceGrant("source-a", sourceA.Path, true);
        var sourceGrantB = new SourceGrant("source-b", sourceB.Path, true);
        FakeWorkspaceSession? sessionA = null;
        FakeWorkspaceSession? sessionB = null;
        var sessions = new RoutingSessionFactory((root, id) =>
        {
            var grant = Path.GetFullPath(root) == Path.GetFullPath(workspaceA.Path) ? sourceGrantA : sourceGrantB;
            var session = new FakeWorkspaceSession(id.Value, [grant]);
            if (grant.SourceId == sourceGrantA.SourceId) sessionA = session;
            else sessionB = session;
            return session;
        });
        var dispatcher = new BarrierUiDispatcher();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessions,
            resourcesFactory: new EmptyWorkspaceResourcesFactory(), uiDispatcher: dispatcher);
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;

        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path, cancellationToken: TestContext.Current.CancellationToken);
        var oldSession = Assert.IsType<FakeWorkspaceSession>(sessionA);
        var oldHit = new SearchHit(oldSession.Id, sourceGrantA.SourceId, "old.md", "old", "old result");
        oldSession.Search = (_, _, _, _) =>
        {
            oldSession.SearchEntered.TrySetResult();
            return oldSession.ReleaseSearch.Task;
        };
        ActivateWindowOperations(viewModelWorkspace);
        var oldSearch = Execute(viewModelSearch.SearchCommand);
        await oldSession.SearchEntered.Task;

        var queued = dispatcher.PauseNextInvoke();
        oldSession.ReleaseSearch.TrySetResult([oldHit]);
        await queued.Entered.Task;

        DeactivateWindowOperations(viewModelWorkspace);
        ActivateWindowOperations(viewModelWorkspace);
        await viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path, cancellationToken: TestContext.Current.CancellationToken);
        var newSession = Assert.IsType<FakeWorkspaceSession>(sessionB);
        var newHit = new SearchHit(newSession.Id, sourceGrantB.SourceId, "new.md", "new", "new result");
        newSession.Search = (_, _, _, _) => Task.FromResult<IReadOnlyList<SearchHit>>([newHit]);
        var newSearch = Execute(viewModelSearch.SearchCommand);
        await newSearch;
        Assert.Same(newHit, Assert.Single(viewModelSearch.Results));

        queued.Release.TrySetResult();
        await oldSearch;

        Assert.Same(newHit, Assert.Single(viewModelSearch.Results));
        Assert.Equal(0, oldSession.WriteCalls);
        Assert.Equal(0, newSession.WriteCalls);
        DeactivateWindowOperations(viewModelWorkspace);
        await viewModelSources.DisposeWatchersAsync();
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task WorkspaceObserverFailureAfterOwnerTransitionStillDisposesSupersededOwner()
    {
        using var workspaceA = new TemporaryDirectory();
        using var workspaceB = new TemporaryDirectory();
        using var sourceA = new TemporaryDirectory();
        using var sourceB = new TemporaryDirectory();
        var grantA = new SourceGrant("source-a", sourceA.Path, true);
        var grantB = new SourceGrant("source-b", sourceB.Path, true);
        FakeWorkspaceSession? sessionB = null;
        var sessions = new RoutingSessionFactory((root, id) =>
        {
            var workspaceIsA = Path.GetFullPath(root) == Path.GetFullPath(workspaceA.Path);
            var session = new FakeWorkspaceSession(id.Value, [workspaceIsA ? grantA : grantB]);
            if (!workspaceIsA) sessionB = session;
            return session;
        });
        var resources = new TrackingWorkspaceResourcesFactory();
        var viewModelModules = WorkspaceViewModelFixture.Create(sessionFactory: sessions, resourcesFactory: resources,
            uiDispatcher: new InlineUiDispatcher());
        var viewModel = viewModelModules.Document;
        var viewModelSearch = viewModelModules.Search;
        var viewModelSources = viewModelModules.SourceManager;
        var viewModelWorkspace = viewModelModules.Workspace;

        await viewModelWorkspace.OpenWorkspaceAsync(workspaceA.Path, cancellationToken: TestContext.Current.CancellationToken);
        var oldOwner = Assert.Single(resources.Created);
        var throwOnSourcesNotification = true;
        viewModelSources.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModelSources.Sources) && throwOnSourcesNotification)
            {
                throwOnSourcesNotification = false;
                throw new InvalidOperationException("Synthetic observer failure.");
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => viewModelWorkspace.OpenWorkspaceAsync(workspaceB.Path, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(2, resources.Created.Count);
        Assert.Equal(1, oldOwner.DisposeCalls);
        Assert.Equal(Path.GetFullPath(workspaceB.Path), viewModelWorkspace.WorkspacePath);
        Assert.Equal(grantB.SourceId, Assert.Single(viewModelSources.Sources).SourceId);
        Assert.DoesNotContain(viewModelSources.Sources, grant => grant.SourceId == grantA.SourceId);
        Assert.True(resources.Created[1].Activated);
        Assert.False(resources.Created[1].IsDisposed);
        var searchCalls = 0;
        Assert.NotNull(sessionB);
        sessionB!.Search = (_, _, _, scope) =>
        {
            searchCalls++;
            Assert.Equal([grantB.SourceId], scope);
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        };
        ActivateWindowOperations(viewModelWorkspace);
        await Execute(viewModelSearch.SearchCommand);
        Assert.Equal(1, searchCalls);
        DeactivateWindowOperations(viewModelWorkspace);
        resources.Created[1].Dispose();
    }

    private static void ActivateWindowOperations(WorkspaceViewModel workspace)
    {
        workspace.Operations.Deactivate();
        workspace.Operations.Activate();
        workspace.Presentation.CaptureOwner().Resources?.Activate();
    }

    private static void DeactivateWindowOperations(WorkspaceViewModel workspace) => workspace.Operations.Deactivate();

    private static Task<Unit> Execute(System.Windows.Input.ICommand command) =>
        ((ReactiveCommand<Unit, Unit>)command).Execute().ToTask();

    private static Task<Unit> ExecuteHit(System.Windows.Input.ICommand command, SearchHit hit) =>
        ((ReactiveCommand<SearchHit, Unit>)command).Execute(hit).ToTask();

    private sealed class InlineUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class BarrierUiDispatcher : IUiDispatcher
    {
        private Barrier? _next;
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Barrier PauseNextInvoke()
        {
            var barrier = new Barrier();
            Assert.Null(Interlocked.CompareExchange(ref _next, barrier, null));
            return barrier;
        }
        public Task InvokeAsync(Action action)
        {
            var barrier = Interlocked.Exchange(ref _next, null);
            return barrier is null ? Invoke(action) : WaitThenInvoke(action, barrier);
        }
        public Task<T> InvokeAsync<T>(Func<T> action)
        {
            var barrier = Interlocked.Exchange(ref _next, null);
            return barrier is null ? Task.FromResult(action()) : WaitThenInvoke(action, barrier);
        }
        private static Task Invoke(Action action) { action(); return Task.CompletedTask; }
        private static async Task WaitThenInvoke(Action action, Barrier barrier)
        {
            barrier.Entered.TrySetResult();
            await barrier.Release.Task;
            action();
        }
        private static async Task<T> WaitThenInvoke<T>(Func<T> action, Barrier barrier)
        {
            barrier.Entered.TrySetResult();
            await barrier.Release.Task;
            return action();
        }
        internal sealed class Barrier
        {
            public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private sealed class QueueMarkdownScanner(params MarkdownScanResult[] results) : IMarkdownSourceScanner
    {
        public int Calls { get; private set; }
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(results[Calls++]);
        }
    }

    private sealed class NeverOpenSessionFactory : IWorkspaceSessionFactory
    {
        public int OpenCalls { get; private set; }
        public int WriteCalls { get; private set; }
        public Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken)
        {
            OpenCalls++;
            return Task.FromException<IWorkspaceSession>(new InvalidOperationException("Read-only preview must not open a session."));
        }
    }

    private sealed class RoutingSessionFactory(Func<string, WorkspaceId, FakeWorkspaceSession> create) : IWorkspaceSessionFactory
    {
        public Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken) =>
            Task.FromResult<IWorkspaceSession>(create(root, id));
    }

    private sealed class FakeWorkspaceSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceSession
    {
        public string Id { get; } = id;
        public int WriteCalls { get; private set; }
        public Func<string, string, int, IReadOnlyCollection<string>, Task<IReadOnlyList<SearchHit>>> Search { get; set; } =
            (_, _, _, _) => Task.FromResult<IReadOnlyList<SearchHit>>([]);
        public TaskCompletionSource SearchEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<SearchHit>> ReleaseSearch { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult(grants);
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken)
        { WriteCalls++; return Task.CompletedTask; }
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken)
        { WriteCalls++; return Task.CompletedTask; }
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(grants.Where(grant => grant.IsEnabled).Select(grant => grant.SourceId).ToArray());
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) =>
            Search(workspaceId, query, limit, sourceScope);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>(Array.Empty<string>());
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default)
        { WriteCalls++; return Task.CompletedTask; }
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default)
        { WriteCalls++; return Task.FromResult(SourceIndexCleanupDisposition.Completed); }
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => Task.FromResult(BookmarkSaveStatus.SourceNotAuthorized);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BookmarkReference>>([]);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class EmptyWorkspaceResourcesFactory : IWorkspaceResourcesFactory
    {
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken) => new EmptyWorkspaceResources(session);
    }

    private sealed class TrackingWorkspaceResourcesFactory : IWorkspaceResourcesFactory
    {
        public List<TrackingWorkspaceResources> Created { get; } = [];
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken)
        {
            var resources = new TrackingWorkspaceResources(session);
            Created.Add(resources);
            return resources;
        }
    }

    private sealed class TrackingWorkspaceResources(IWorkspaceSession session) : IWorkspaceResources
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed { get; private set; }
        public int DisposeCalls { get; private set; }
        public bool Activated { get; private set; }
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => true;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() => Activated = true;
        public void Dispose() { DisposeCalls++; IsDisposed = true; }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class EmptyWorkspaceResources(IWorkspaceSession session) : IWorkspaceResources
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed { get; private set; }
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => true;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() => IsDisposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "maiksb-presentation-unit", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
            Path = ResolveAliases(Path);
        }
        public string Path { get; }
        public void Dispose() => Directory.Delete(Path, recursive: true);

        private static string ResolveAliases(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var current = System.IO.Path.GetPathRoot(full)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, full).Split(System.IO.Path.DirectorySeparatorChar,
                         StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target) current = target.FullName;
            }
            return current;
        }
    }
}
