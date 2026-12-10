using MaiksB.Studio.Localization;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.ViewModels;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises the real search presentation workflow with only the application session port and a fake UI dispatcher.</summary>
public sealed class SearchViewModelTests
{
    [Fact]
    [Trait("Suite", "Unit")]
    public async Task SearchCommandPublishesAuthorizedFakeSessionResults()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        var hit = new SearchHit(session.Id, source.SourceId, "note.md", "revision-1", "synthetic match");
        session.Search = (_, query, _, scope, _) =>
        {
            Assert.Equal("synthetic query", query);
            Assert.Equal([source.SourceId], scope);
            return Task.FromResult<IReadOnlyList<SearchHit>>([hit]);
        };
        var (viewModel, operations, workspace) = Create(dispatcher, session, source);

        await Execute(viewModel.SearchCommand);

        Assert.Same(hit, Assert.Single(viewModel.Results));
        Assert.Equal("Suchergebnisse: 1", viewModel.Status);
        Assert.Same(session, workspace.CaptureOwner().Session);
        Assert.False(operations.IsBusy);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task SelectedSourceModePassesOnlySelectedCurrentGrantToExistingSearch()
    {
        var dispatcher = new InlineSearchDispatcher();
        var first = new SourceGrant("source-one", "/synthetic/one", true);
        var second = new SourceGrant("source-two", "/synthetic/two", true);
        var session = new SearchSession("workspace-one", [first, second]);
        var hit = new SearchHit(session.Id, second.SourceId, "same.md", "revision-2", "synthetic match");
        session.Search = (_, _, _, scope, _) =>
        {
            Assert.Equal([second.SourceId], scope);
            return Task.FromResult<IReadOnlyList<SearchHit>>([hit]);
        };
        var (viewModel, _, _) = Create(dispatcher, session, first, [second]);
        viewModel.IsAllSources = false;
        var selected = viewModel.SourceOptions.Single(option => option.SourceId == second.SourceId);
        selected.IsSelected = true;
        Assert.Equal([second.SourceId], viewModel.CaptureOpenScope().Select(grant => grant.SourceId));
        selected.IsSelected = false;
        Assert.Empty(viewModel.CaptureOpenScope());
        selected.IsSelected = true;

        await Execute(viewModel.SearchCommand);

        Assert.Same(hit, Assert.Single(viewModel.Results));
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task EmptySelectedSourceModeDoesNotCallSearchAdapterAndExplainsEmptyScope()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        var calls = 0;
        session.Search = (_, _, _, _, _) =>
        {
            calls++;
            throw new InvalidOperationException("An empty UI scope must not reach the adapter.");
        };
        var (viewModel, _, _) = Create(dispatcher, session, source);
        viewModel.IsAllSources = false;

        await Execute(viewModel.SearchCommand);

        Assert.Equal(0, calls);
        Assert.Empty(viewModel.Results);
        Assert.Equal(WorkspaceCopy.For(UiLanguage.Deutsch).SearchNoSourcesSelected, viewModel.Status);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task ChangingFilterCancelsPendingSearchAndDropsItsResults()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Search = async (_, _, _, _, token) =>
        {
            entered.TrySetResult();
            return await release.Task.WaitAsync(token);
        };
        var (viewModel, _, _) = Create(dispatcher, session, source);
        var search = viewModel.SearchCommand.Execute().ToTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        viewModel.IsAllSources = false;
        await search.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(viewModel.Results);
        Assert.Empty(viewModel.PresentedResults);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task FilterChangeAtQueuedSearchCommitIsExpectedAndNextSearchStillWorks()
    {
        var dispatcher = new BarrierSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        var adapterEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstHit = new SearchHit(session.Id, source.SourceId, "old.md", "revision-old", "old result");
        var nextHit = new SearchHit(session.Id, source.SourceId, "new.md", "revision-new", "new result");
        var calls = 0;
        session.Search = async (_, _, _, _, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                adapterEntered.TrySetResult();
                return await releaseFirst.Task;
            }
            return [nextHit];
        };
        var (viewModel, operations, _) = Create(dispatcher, session, source);
        viewModel.Results.Add(firstHit);
        viewModel.SelectedHit = firstHit;

        var firstSearch = viewModel.SearchCommand.Execute().ToTask();
        BarrierSearchDispatcher.Barrier? queuedCommit = null;
        try
        {
            await adapterEntered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
            queuedCommit = dispatcher.PauseNextInvoke();
            releaseFirst.TrySetResult([firstHit]);
            await queuedCommit.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

            viewModel.IsAllSources = false;
            queuedCommit.Release.TrySetResult();
            await firstSearch.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Empty(viewModel.Results);
            Assert.Null(viewModel.SelectedHit);
            Assert.Null(viewModel.OperationError);
            Assert.False(operations.IsBusy);

            viewModel.IsAllSources = true;
            await Execute(viewModel.SearchCommand);

            Assert.Same(nextHit, Assert.Single(viewModel.Results));
            Assert.Null(viewModel.OperationError);
            Assert.Equal(2, calls);
        }
        finally
        {
            releaseFirst.TrySetResult(Array.Empty<SearchHit>());
            queuedCommit?.Release.TrySetResult();
        }
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task FilterCancellationAfterNonCooperativeSearchReturnsIsExpectedAndNextSearchStillWorks()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        var adapterEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstHit = new SearchHit(session.Id, source.SourceId, "old.md", "revision-old", "old result");
        var nextHit = new SearchHit(session.Id, source.SourceId, "new.md", "revision-new", "new result");
        var calls = 0;
        session.Search = async (_, _, _, _, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                adapterEntered.TrySetResult();
                return await releaseFirst.Task;
            }
            return [nextHit];
        };
        var (viewModel, operations, _) = Create(dispatcher, session, source);
        viewModel.Results.Add(firstHit);
        viewModel.SelectedHit = firstHit;

        var firstSearch = viewModel.SearchCommand.Execute().ToTask();
        try
        {
            await adapterEntered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
            viewModel.IsAllSources = false;
            releaseFirst.TrySetResult([firstHit]);
            await firstSearch.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Empty(viewModel.Results);
            Assert.Null(viewModel.SelectedHit);
            Assert.Null(viewModel.OperationError);
            Assert.False(operations.IsBusy);

            viewModel.IsAllSources = true;
            await Execute(viewModel.SearchCommand);

            Assert.Same(nextHit, Assert.Single(viewModel.Results));
            Assert.Null(viewModel.OperationError);
            Assert.Equal(2, calls);
        }
        finally
        {
            releaseFirst.TrySetResult(Array.Empty<SearchHit>());
        }
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public void WorkspaceRoundTripResetsSourceFilterAndOldResults()
    {
        var dispatcher = new InlineSearchDispatcher();
        var sourceA = new SourceGrant("source-a", "/synthetic/a", true);
        var sessionA = new SearchSession("workspace-a", [sourceA]);
        var (viewModel, _, workspace) = Create(dispatcher, sessionA, sourceA);
        viewModel.IsAllSources = false;
        viewModel.SourceOptions.Single().IsSelected = true;
        var stale = new SearchHit(sessionA.Id, sourceA.SourceId, "same.md", "revision-a", "old workspace result");
        viewModel.Results.Add(stale);
        viewModel.SelectedHit = stale;

        var sourceB = new SourceGrant("source-b", "/synthetic/b", true);
        workspace.AdoptWorkspace(new SearchSession("workspace-b", [sourceB]), null, [], [sourceB], "/synthetic");
        viewModel.ClearForWorkspaceChange();
        Assert.True(viewModel.IsAllSources);
        Assert.Equal("source-b", Assert.Single(viewModel.SourceOptions).SourceId);
        Assert.False(viewModel.SourceOptions[0].IsSelected);
        Assert.Empty(viewModel.Results);
        Assert.Null(viewModel.SelectedHit);

        workspace.AdoptWorkspace(sessionA, null, [], [sourceA], "/synthetic");
        viewModel.ClearForWorkspaceChange();
        Assert.True(viewModel.IsAllSources);
        Assert.Equal("source-a", Assert.Single(viewModel.SourceOptions).SourceId);
        Assert.False(viewModel.SourceOptions[0].IsSelected);
        Assert.DoesNotContain(stale, viewModel.Results);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task MissingWorkspaceIsRejectedWithoutCallingSearchIndex()
    {
        var dispatcher = new InlineSearchDispatcher();
        var session = new SearchSession("workspace-one", []);
        session.Search = (_, _, _, _, _) => throw new InvalidOperationException("No workspace scope should be queried.");
        var (viewModel, _, _) = Create(dispatcher, session: null, source: null);

        await Execute(viewModel.SearchCommand);

        Assert.Empty(viewModel.Results);
        Assert.Equal(WorkspaceCopy.For(UiLanguage.Deutsch).WorkspaceClosed, viewModel.Status);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task UnexpectedSearchAdapterFailureIsLocalizedAndDoesNotFaultTheCommand()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        session.Search = (_, _, _, _, _) => throw new InvalidOperationException("/private/path/secret.md");
        var (viewModel, operations, _) = Create(dispatcher, session, source);

        await Execute(viewModel.SearchCommand);

        Assert.Equal(SearchViewModel.SearchOperationError.Unexpected, viewModel.OperationError);
        Assert.Equal(WorkspaceCopy.For(UiLanguage.Deutsch).ScanFailed, viewModel.Status);
        Assert.DoesNotContain("secret.md", viewModel.Status, StringComparison.Ordinal);
        Assert.False(operations.IsBusy);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task SearchStatusTracksLanguageAcrossResultsAndReactivationDuringOperation()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        session.Search = async (_, _, _, _, token) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            return await release.Task.WaitAsync(token);
        };
        var (viewModel, _, workspace) = Create(dispatcher, session, source);
        var activated = viewModel.Activator.Activate();

        var searching = Execute(viewModel.SearchCommand);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        workspace.Language = UiLanguage.English;
        release.TrySetResult([new SearchHit(session.Id, source.SourceId, "note.md", "revision-1", "match")]);
        await searching.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Search results: 1", viewModel.Status);

        session.Search = (_, _, _, _, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        };
        await Execute(viewModel.SearchCommand);
        Assert.Empty(viewModel.Results);
        Assert.Equal("Search results: 0", viewModel.Status);

        activated.Dispose();
        workspace.Language = UiLanguage.Deutsch;
        using var reactivated = viewModel.Activator.Activate();
        Assert.Equal("Suchergebnisse: 0", viewModel.Status);
        Assert.Equal(2, calls);
        workspace.Language = UiLanguage.English;
        Assert.Equal("Search results: 0", viewModel.Status);
        workspace.Language = UiLanguage.Deutsch;
        Assert.Equal("Suchergebnisse: 0", viewModel.Status);
        Assert.Equal(2, calls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task BusyRejectedSearchDoesNotClearItsPreviousMessage()
    {
        var dispatcher = new InlineSearchDispatcher();
        var source = new SourceGrant("source-one", "/synthetic/source", true);
        var session = new SearchSession("workspace-one", [source]);
        session.Search = (_, _, _, _, _) => Task.FromResult<IReadOnlyList<SearchHit>>(
            [new SearchHit("foreign-workspace", source.SourceId, "foreign.md", "revision", "mismatch")]);
        var (viewModel, operations, _) = Create(dispatcher, session, source);

        await Execute(viewModel.SearchCommand);
        var expectedMessage = viewModel.Status;
        Assert.Equal(SearchViewModel.SearchOperationError.Expected, viewModel.OperationError);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busyOperation = operations.RunAsync(async (token, _) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        await Execute(viewModel.SearchCommand);

        Assert.Equal(expectedMessage, viewModel.Status);
        Assert.Equal(SearchViewModel.SearchOperationError.Expected, viewModel.OperationError);
        release.TrySetResult();
        await busyOperation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task QueuedSearchCommitAfterWorkspaceAndLifecycleChangeKeepsCurrentPresentation()
    {
        var dispatcher = new BarrierSearchDispatcher();
        var sourceA = new SourceGrant("source-a", "/synthetic/a", true);
        var sessionA = new SearchSession("workspace-a", [sourceA]);
        var hitA = new SearchHit(sessionA.Id, sourceA.SourceId, "old.md", "old", "old result");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<SearchHit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        sessionA.Search = async (_, _, _, _, token) =>
        {
            entered.TrySetResult();
            return await release.Task.WaitAsync(token);
        };
        var (viewModel, operations, workspace) = Create(dispatcher, sessionA, sourceA);
        var retained = new SearchHit("workspace-b", "source-b", "new.md", "new", "current result");
        viewModel.Results.Add(retained);
        viewModel.SelectedHit = retained;

        var searching = viewModel.SearchCommand.Execute().ToTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        var queuedCommit = dispatcher.PauseNextInvoke();
        release.TrySetResult([hitA]);
        await queuedCommit.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        operations.Deactivate();
        operations.Activate();
        var nextSession = new SearchSession("workspace-b", [new SourceGrant("source-b", "/synthetic/b", true)]);
        workspace.AdoptWorkspace(nextSession, null, []);
        queuedCommit.Release.TrySetResult();
        await searching.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(retained, Assert.Single(viewModel.Results));
        Assert.Same(retained, viewModel.SelectedHit);
        Assert.NotSame(sessionA, workspace.CaptureOwner().Session);
        Assert.NotSame(hitA, retained);
    }

    private static (SearchViewModel ViewModel, WorkspaceOperationLifecycle Operations, WorkspacePresentationContext Workspace)
        Create(IUiDispatcher dispatcher, SearchSession? session, SourceGrant? source, IReadOnlyList<SourceGrant>? additionalSources = null)
    {
        var workspace = new WorkspacePresentationContext();
        if (session is not null) workspace.AdoptWorkspace(session, null, []);
        if (source is not null) workspace.AddVisibleSource(source);
        if (additionalSources is not null)
            foreach (var additional in additionalSources) workspace.AddVisibleSource(additional);
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var viewModel = new SearchViewModel(new SearchDocuments(), workspace, operations, dispatcher)
        {
            SearchQuery = "synthetic query"
        };
        return (viewModel, operations, workspace);
    }

    private static Task Execute(System.Windows.Input.ICommand command) =>
        ((ReactiveUI.Reactive.ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit>)command).Execute().ToTask();

    private sealed class SearchSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceSession
    {
        public string Id { get; } = id;
        public Func<string, string, int, IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyList<SearchHit>>> Search { get; set; } =
            (_, _, _, _, _) => Task.FromResult<IReadOnlyList<SearchHit>>([]);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) => Task.FromResult(grants);
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(grants.Where(grant => grant.IsEnabled).Select(grant => grant.SourceId).ToArray());
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Search(workspaceId, query, limit, sourceScope, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SourceIndexCleanupDisposition.Completed);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) =>
            Task.FromResult(BookmarkSaveStatus.SourceNotAuthorized);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BookmarkReference>>([]);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }

    private class InlineSearchDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class BarrierSearchDispatcher : IUiDispatcher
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
            if (barrier is null) { action(); return Task.CompletedTask; }
            return WaitThenInvoke(action, barrier);
        }
        public Task<T> InvokeAsync<T>(Func<T> action)
        {
            var barrier = Interlocked.Exchange(ref _next, null);
            return barrier is null ? Task.FromResult(action()) : WaitThenInvoke(action, barrier);
        }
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
}
