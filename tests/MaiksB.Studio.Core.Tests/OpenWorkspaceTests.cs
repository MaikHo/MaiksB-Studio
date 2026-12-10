using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Tests;

public sealed class OpenWorkspaceTests
{
    [Fact]
    public async Task PrepareAsync_ExplicitlyResolvesAndOpensThenExcludesOverlappingGrantBeforeResources()
    {
        var events = new List<string>();
        var id = WorkspaceId.Create();
        var grants = new[]
        {
            new SourceGrant("overlap", "/workspace/notes", true),
            new SourceGrant("visible", "/sources/notes", true)
        };
        var session = new FakeSession(id.Value, grants, events);
        var resourcesFactory = new FakeResourcesFactory(events);
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), events),
            new FakeSessionFactory(session, events), resourcesFactory);

        await using var preparation = await useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "resolve:/workspace", $"open:{id.Value}", "grants", "disable:overlap", "grants", "index-source-ids", "resources:visible" }, events);
        Assert.Equal(id, preparation.Id);
        Assert.Equal("/workspace", preparation.Root);
        Assert.Equal("visible", Assert.Single(preparation.VisibleSources).SourceId);
        Assert.Contains("overlap", preparation.ExcludedSourceIds);
        Assert.Contains("overlap", preparation.RevocationCleanupCandidates.Select(grant => grant.SourceId));
        Assert.Same(session, preparation.Resources.Session);
        Assert.False(preparation.Resources.IsDisposed);
        Assert.False(session.Enabled.Single(grant => grant.SourceId == "overlap").IsEnabled);
    }

    [Fact]
    public async Task PrepareAsync_ReportsOnlyResidualIndexRowsAndFlagsUnknownIndexReads()
    {
        var id = WorkspaceId.Create();
        var grants = new[]
        {
            new SourceGrant("residual", "/sources/residual", false),
            new SourceGrant("already-clean", "/sources/clean", false)
        };
        var session = new FakeSession(id.Value, grants, []) { IndexedSourceIds = ["residual"] };
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), []),
            new FakeSessionFactory(session, []), new FakeResourcesFactory([]));

        await using var preparation = await useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken);

        Assert.Equal("residual", Assert.Single(preparation.RevocationCleanupCandidates).SourceId);
        Assert.False(preparation.RevocationCleanupStateUnknown);
        Assert.Empty(preparation.VisibleSources);

        session.IndexedSourceReadFailure = new WorkspacePersistenceException();
        await using var unreadablePreparation = await useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken);
        Assert.Equal(2, unreadablePreparation.RevocationCleanupCandidates.Count);
        Assert.True(unreadablePreparation.RevocationCleanupStateUnknown);
        Assert.Empty(unreadablePreparation.VisibleSources);
    }

    [Fact]
    public async Task PrepareAsync_DisableStorageFailureKeepsGrantExcludedAndSkipsDerivedCleanup()
    {
        var events = new List<string>();
        var id = WorkspaceId.Create();
        var grants = new[] { new SourceGrant("overlap", "/workspace/notes", true) };
        var session = new FakeSession(id.Value, grants, events) { DisableFailure = new WorkspacePersistenceException() };
        var resourcesFactory = new FakeResourcesFactory(events);
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), events),
            new FakeSessionFactory(session, events), resourcesFactory);

        await using var preparation = await useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken);

        Assert.Contains("overlap", preparation.ExcludedSourceIds);
        Assert.True(session.Enabled.Single().IsEnabled);
        Assert.Contains("disable:overlap", events);
        Assert.DoesNotContain("cleanup:overlap", events);
        Assert.Contains("resources:", events);
    }

    [Fact]
    public async Task PrepareAsync_UnexpectedDisableDefectIsNotReportedAsOrdinaryPersistenceFailure()
    {
        var events = new List<string>();
        var id = WorkspaceId.Create();
        var session = new FakeSession(id.Value, [new SourceGrant("overlap", "/workspace/notes", true)], events)
        { DisableFailure = new InvalidOperationException("synthetic defect") };
        var resources = new FakeResourcesFactory(events);
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), events),
            new FakeSessionFactory(session, events), resources);

        await Assert.ThrowsAsync<InvalidOperationException>(() => useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken));

        Assert.DoesNotContain("cleanup:overlap", events);
        Assert.False(resources.Created);
    }

    [Fact]
    public async Task PrepareAsync_RejectsMismatchedBoundSessionAndNeverCreatesHostResources()
    {
        var resources = new FakeResourcesFactory([]);
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", WorkspaceId.Create()), []),
            new FakeSessionFactory(new FakeSession(WorkspaceId.Create().Value, [], []), []), resources);

        await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken));

        Assert.False(resources.Created);
    }

    [Fact]
    public async Task PrepareAsync_IdentityResolutionMustRemainBoundToHostSelectedRoot()
    {
        var resources = new FakeResourcesFactory([]);
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/other-workspace", WorkspaceId.Create()), []),
            new FakeSessionFactory(new FakeSession("unused", [], []), []), resources);

        await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken));

        Assert.False(resources.Created);
    }

    [Fact]
    public async Task PrepareAsync_UntransferredResourcesAreDisposedAndTransferredOwnerHasSingleHostOwner()
    {
        var resourcesFactory = new FakeResourcesFactory([]);
        var id = WorkspaceId.Create();
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), []),
            new FakeSessionFactory(new FakeSession(id.Value, [], []), []), resourcesFactory);
        var preparation = await useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken);
        var unclaimed = preparation.Resources;

        await preparation.DisposeAsync();

        Assert.True(unclaimed.IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => Task.FromResult(preparation.Resources));

        var transferredPreparation = await useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken);
        var hostOwner = transferredPreparation.TransferResources();
        await transferredPreparation.DisposeAsync();
        Assert.False(hostOwner.IsDisposed);
        await hostOwner.DisposeAsync();
        Assert.True(hostOwner.IsDisposed);
    }

    [Fact]
    public async Task PrepareAsync_RejectsAndDisposesResourcesBoundToAnotherSessionExactlyOnce()
    {
        var id = WorkspaceId.Create();
        var validSession = new FakeSession(id.Value, [], []);
        var wrongSession = new FakeSession(WorkspaceId.Create().Value, [], []);
        var wrongOwner = new FakeResources(wrongSession);
        var resourcesFactory = new FakeResourcesFactory([]) { SuppliedResources = wrongOwner };
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), []),
            new FakeSessionFactory(validSession, []), resourcesFactory);

        await Assert.ThrowsAsync<WorkspaceOpenRejectedException>(() => useCase.PrepareAsync("/workspace", TestContext.Current.CancellationToken));

        Assert.Equal(1, wrongOwner.DisposeCount);
        Assert.True(wrongOwner.IsDisposed);
    }

    [Fact]
    public async Task PrepareAsync_CancellationAfterGrantReadPublishesNoResources()
    {
        using var cancellation = new CancellationTokenSource();
        var id = WorkspaceId.Create();
        var grantsRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new FakeSession(id.Value, [], [])
        {
            AfterGrantRead = () =>
            {
                grantsRead.TrySetResult();
                cancellation.Cancel();
            }
        };
        var resources = new FakeResourcesFactory([]);
        var useCase = new OpenWorkspace(new FakeIdentityResolver(new("/workspace", id), []),
            new FakeSessionFactory(session, []), resources);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => useCase.PrepareAsync("/workspace", cancellation.Token));

        await grantsRead.Task;
        Assert.False(resources.Created);
    }

    private sealed class FakeIdentityResolver(WorkspaceIdentityResolution result, List<string> events) : IWorkspaceIdentityResolver
    {
        public Task<WorkspaceIdentityResolution> ResolveAsync(string selectedRoot, CancellationToken cancellationToken)
        {
            events.Add("resolve:" + selectedRoot);
            return Task.FromResult(result);
        }
    }

    private sealed class FakeSessionFactory(IWorkspaceSession session, List<string> events) : IWorkspaceSessionFactory
    {
        public Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken)
        {
            events.Add("open:" + id.Value);
            return Task.FromResult(session);
        }
    }

    private sealed class FakeResourcesFactory(List<string> events) : IWorkspaceResourcesFactory
    {
        public bool Created { get; private set; }
        public IWorkspaceResources? SuppliedResources { get; init; }
        public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Created = true;
            events.Add("resources:" + string.Join(",", grants.Select(grant => grant.SourceId)));
            return SuppliedResources ?? new FakeResources(session);
        }
    }

    private sealed class FakeSession(string id, IReadOnlyList<SourceGrant> grants, List<string> events) : IWorkspaceSession
    {
        private readonly List<SourceGrant> _grants = grants.ToList();
        public string Id { get; } = id;
        public Action? AfterGrantRead { get; init; }
        public Exception? DisableFailure { get; init; }
        public IReadOnlyCollection<string>? IndexedSourceIds { get; init; }
        public Exception? IndexedSourceReadFailure { get; set; }
        public IReadOnlyList<SourceGrant> Enabled => _grants;
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default)
        {
            events.Add("disable:" + sourceId);
            if (DisableFailure is not null) throw DisableFailure;
            var index = _grants.FindIndex(grant => grant.SourceId == sourceId);
            if (index >= 0) _grants[index] = _grants[index] with { IsEnabled = false };
            return Task.CompletedTask;
        }
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default)
        { events.Add("cleanup:" + sourceId); return Task.FromResult(SourceIndexCleanupDisposition.Completed); }
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default)
        {
            events.Add("index-source-ids");
            if (IndexedSourceReadFailure is not null) throw IndexedSourceReadFailure;
            return Task.FromResult(IndexedSourceIds ?? (IReadOnlyCollection<string>)_grants.Where(grant => !grant.IsEnabled).Select(grant => grant.SourceId).ToArray());
        }
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(_grants.Where(grant => grant.IsEnabled).Select(grant => grant.SourceId).ToArray());
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SearchHit>>([]);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            events.Add("grants");
            var snapshot = _grants.ToArray();
            AfterGrantRead?.Invoke();
            return Task.FromResult<IReadOnlyList<SourceGrant>>(snapshot);
        }
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => Task.FromResult(BookmarkSaveStatus.SourceNotAuthorized);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BookmarkReference>>([]);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class FakeResources(IWorkspaceSession session) : IWorkspaceResources
    {
        private int _disposed;
        private int _disposeCount;
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => !IsDisposed;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() { Interlocked.Increment(ref _disposeCount); Interlocked.Exchange(ref _disposed, 1); }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
