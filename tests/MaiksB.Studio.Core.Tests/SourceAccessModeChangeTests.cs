using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

/// <summary>Deterministic interruption and owner-boundary probes; no filesystem or UI capability.</summary>
public sealed class SourceAccessModeChangeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetirementOrCancellationDuringDrainDoesNotCallPermissionStore(bool retire)
    {
        var id = WorkspaceId.Create();
        var session = new FakeSession(id);
        var started = Gate();
        var release = Gate();
        var owner = new FakeOwner(session) { Drain = () => { started.TrySetResult(); return release.Task; } };
        using var cts = new CancellationTokenSource();
        var command = new ChangeSourceAccessMode();
        var task = command.ExecuteAsync(id, session, owner, session.Grant, SourceAccessMode.ReadWrite, true,
            () => true, cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (retire) owner.Retire(); else cts.Cancel();
        release.TrySetResult();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(SourceAccessChangeDisposition.ReopenRequired, result.Disposition);
        Assert.Null(result.Grant);
        Assert.Equal(0, session.Changes);
        Assert.Equal(0, owner.Adds);
        Assert.Equal(SourceAccessMode.ReadOnly, session.Grant.AccessMode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationOrRetirementAfterCommitCannotProjectTheGrantedMode(bool retire)
    {
        var id = WorkspaceId.Create();
        var session = new FakeSession(id);
        var committed = Gate();
        var release = Gate();
        session.AfterCommit = () => { committed.TrySetResult(); return release.Task; };
        var owner = new FakeOwner(session);
        using var cts = new CancellationTokenSource();
        var task = new ChangeSourceAccessMode().ExecuteAsync(id, session, owner, session.Grant,
            SourceAccessMode.ReadWrite, true, () => true, cts.Token);
        await committed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (retire) owner.Retire(); else cts.Cancel();
        release.TrySetResult();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(SourceAccessChangeDisposition.ReopenRequired, result.Disposition);
        Assert.Null(result.Grant);
        Assert.Equal(1, session.Changes);
        Assert.Equal(0, owner.Adds);
        // Durable commit is not rolled back; the caller must reopen to see that persisted fact.
        Assert.Equal(SourceAccessMode.ReadWrite, session.Grant.AccessMode);
        Assert.Equal(1, session.Grant.Generation);
    }

    [Fact]
    public async Task OwnerRebuildFailureDoesNotReturnAUsableGrant()
    {
        var id = WorkspaceId.Create();
        var session = new FakeSession(id);
        var owner = new FakeOwner(session) { Add = _ => false };
        var result = await new ChangeSourceAccessMode().ExecuteAsync(id, session, owner, session.Grant,
            SourceAccessMode.ReadWrite, true, () => true);
        Assert.Equal(SourceAccessChangeDisposition.ReopenRequired, result.Disposition);
        Assert.Null(result.Grant);
        Assert.Equal(1, owner.Adds);
        Assert.Equal(SourceAccessMode.ReadWrite, session.Grant.AccessMode);
    }

    [Fact]
    public async Task CancellationAtOwnerRebuildDrainsTheNewlyAddedResource()
    {
        var id = WorkspaceId.Create();
        var session = new FakeSession(id);
        using var cts = new CancellationTokenSource();
        var owner = new FakeOwner(session) { Add = _ => { cts.Cancel(); return true; } };
        var result = await new ChangeSourceAccessMode().ExecuteAsync(id, session, owner, session.Grant,
            SourceAccessMode.ReadWrite, true, () => true, cts.Token);
        Assert.Equal(SourceAccessChangeDisposition.ReopenRequired, result.Disposition);
        Assert.Null(result.Grant);
        Assert.Equal(1, owner.Adds);
        Assert.Equal(2, owner.Drains);
        Assert.Equal(SourceAccessMode.ReadWrite, session.Grant.AccessMode);
    }

    [Fact]
    public async Task MissingExplicitConfirmationOrForeignWorkspaceNeverDrainsOrMutates()
    {
        var id = WorkspaceId.Create();
        var session = new FakeSession(id);
        var owner = new FakeOwner(session);
        var command = new ChangeSourceAccessMode();
        Assert.Equal(SourceAccessChangeDisposition.Rejected, (await command.ExecuteAsync(id, session, owner,
            session.Grant, SourceAccessMode.ReadWrite, false, () => true)).Disposition);
        Assert.Equal(SourceAccessChangeDisposition.Rejected, (await command.ExecuteAsync(WorkspaceId.Create(),
            session, owner, session.Grant, SourceAccessMode.ReadWrite, true, () => true)).Disposition);
        Assert.Equal(0, owner.Drains);
        Assert.Equal(0, session.Changes);
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FakeSession(WorkspaceId id) : IWorkspaceSession, ISourceAccessModeStore
    {
        public string Id => id.Value;
        public SourceGrant Grant { get; private set; } = new("source", "/synthetic/source", true);
        public int Changes { get; private set; }
        public Func<Task>? AfterCommit { get; set; }
        public async Task<SourceAccessModeChangeResult> ChangeAccessModeAsync(string workspaceId, SourceGrant expected,
            SourceAccessMode mode, CancellationToken cancellationToken)
        {
            Assert.Equal(Id, workspaceId);
            Assert.Equal(Grant, expected);
            Changes++;
            Grant = expected with { AccessMode = mode, Generation = expected.Generation + 1 };
            if (AfterCommit is { } after) await after().ConfigureAwait(false);
            return new(SourceAccessModeChangeStatus.Changed, Grant);
        }
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SourceGrant>>([Grant]);
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class FakeOwner(IWorkspaceSession session) : IWorkspaceResources, IWorkspaceRetirementState
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => [];
        public bool IsDisposed { get; private set; }
        public bool IsRetired { get; private set; }
        public int Drains { get; private set; }
        public int Adds { get; private set; }
        public Func<Task>? Drain { get; init; }
        public Func<SourceGrant, bool>? Add { get; init; }
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) { Adds++; return Add?.Invoke(grant) ?? true; }
        public void Retire() => IsRetired = true;
        public ValueTask StopAndDrainSourceAsync(string sourceId) { Drains++; return new(Drain?.Invoke() ?? Task.CompletedTask); }
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() => IsDisposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
