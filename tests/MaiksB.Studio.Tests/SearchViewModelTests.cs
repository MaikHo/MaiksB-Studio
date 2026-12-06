using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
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
        Assert.Same(session, workspace.Session);
        Assert.False(operations.IsBusy);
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
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var queuedCommit = dispatcher.PauseNextInvoke();
        release.TrySetResult([hitA]);
        await queuedCommit.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        operations.Deactivate();
        operations.Activate();
        workspace.Session = new SearchSession("workspace-b", [new SourceGrant("source-b", "/synthetic/b", true)]);
        queuedCommit.Release.TrySetResult();
        await searching.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(retained, Assert.Single(viewModel.Results));
        Assert.Same(retained, viewModel.SelectedHit);
        Assert.NotSame(sessionA, workspace.Session);
        Assert.NotSame(hitA, retained);
    }

    private static (SearchViewModel ViewModel, WorkspaceOperationLifecycle Operations, WorkspacePresentationContext Workspace)
        Create(IUiDispatcher dispatcher, SearchSession? session, SourceGrant? source)
    {
        var workspace = new WorkspacePresentationContext { Session = session };
        if (source is not null) workspace.Sources.Add(source);
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var viewModel = new SearchViewModel(new SearchDocuments(), workspace, operations, dispatcher)
        {
            SearchQuery = "synthetic query"
        };
        return (viewModel, operations, workspace);
    }

    private static Task Execute(System.Windows.Input.ICommand command) =>
        ((ReactiveUI.ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit>)command).Execute().ToTask();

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
        public Task<IReadOnlyList<SourceGrant>> GetEnabledSourcesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SourceGrant>>(grants.Where(grant => grant.IsEnabled).ToArray());
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SourceIndexCleanupDisposition.Completed);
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
