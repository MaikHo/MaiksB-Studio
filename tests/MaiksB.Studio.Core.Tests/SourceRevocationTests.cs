using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;

namespace MaiksB.Studio.Core.Tests;

public sealed class SourceRevocationTests
{
    private static readonly SourceGrant Grant = new("source-a", "/sources/a", true);

    [Fact]
    public async Task ExecuteAsync_RejectsWrongWorkspaceAndRootBeforeAnyMutation()
    {
        var session = new FakeSession("workspace-a", [Grant]);
        var otherSession = new FakeSession("workspace-b", [Grant]);
        var owner = new FakeOwner(otherSession);
        var useCase = new RevokeSource();
        var publications = 0;

        var wrongOwner = await useCase.ExecuteAsync(session, owner, Grant, _ => { publications++; return Task.CompletedTask; }, TestContext.Current.CancellationToken);
        var wrongRoot = await useCase.ExecuteAsync(session, new FakeOwner(session), Grant with { Root = "/sources/other" },
            _ => { publications++; return Task.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.False(wrongOwner.ScopeMatched);
        Assert.False(wrongRoot.ScopeMatched);
        Assert.DoesNotContain("disable", session.Events);
        Assert.DoesNotContain("drain", session.Events);
        Assert.DoesNotContain("cleanup", session.Events);
        Assert.Empty(otherSession.Events);
        Assert.Equal(0, publications);
    }

    [Fact]
    public async Task ExecuteAsync_PublishesAfterGrantCommitAndWaitsForOwnerDrainBeforeCleanup()
    {
        var session = new FakeSession("workspace-a", [Grant]);
        var drainStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDrain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new FakeOwner(session, async sourceId =>
        {
            Assert.Equal(Grant.SourceId, sourceId);
            drainStarted.TrySetResult();
            await releaseDrain.Task;
        });
        var useCase = new RevokeSource();
        var events = session.Events;

        var operation = useCase.ExecuteAsync(session, owner, Grant, _ =>
        {
            events.Add("ui-hide");
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
        await drainStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "read-grants", "disable", "ui-hide", "drain" }, events);
        Assert.False(operation.IsCompleted);
        Assert.DoesNotContain("cleanup", events);

        releaseDrain.TrySetResult();
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        Assert.Equal(SourceRevocationCommitState.Confirmed, result.CommitState);
        Assert.Equal(SourceRevocationCleanupState.Completed, result.CleanupState);
        Assert.Equal(new[] { "read-grants", "disable", "ui-hide", "drain", "read-grants", "cleanup" }, events);
    }

    [Fact]
    public async Task ExecuteAsync_UnconfirmedDisableDoesNotDrainOrClean()
    {
        var session = new FakeSession("workspace-a", [Grant]) { DisableFailure = new WorkspacePersistenceException() };
        var owner = new FakeOwner(session);
        var publications = 0;

        var result = await new RevokeSource().ExecuteAsync(session, owner, Grant,
            _ => { publications++; return Task.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.Equal(SourceRevocationCommitState.NotCommitted, result.CommitState);
        Assert.Equal(SourceRevocationFailureKind.ExpectedPersistence, result.FailureKind);
        Assert.Equal(SourceRevocationCleanupState.NotAttempted, result.CleanupState);
        Assert.Equal(0, publications);
        Assert.DoesNotContain("drain", session.Events);
        Assert.DoesNotContain("cleanup", session.Events);
        Assert.Contains(session.Grants, grant => grant.IsEnabled);
    }

    [Fact]
    public async Task ExecuteAsync_UnknownDisableStateHidesAndDrainsButDoesNotClean()
    {
        var session = new FakeSession("workspace-a", [Grant])
        {
            DisableFailure = new WorkspacePersistenceException(),
            MutateBeforeDisableFailure = true,
            FailGrantReadNumber = 2
        };
        var owner = new FakeOwner(session);
        SourceRevocationCommitState? published = null;

        var result = await new RevokeSource().ExecuteAsync(session, owner, Grant,
            state => { published = state; return Task.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.Equal(SourceRevocationCommitState.Unknown, result.CommitState);
        Assert.Equal(SourceRevocationCommitState.Unknown, published);
        Assert.Equal(SourceRevocationCleanupState.NotAttempted, result.CleanupState);
        Assert.Contains("drain", session.Events);
        Assert.DoesNotContain("cleanup", session.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ConfirmedDisableKeepsCommitWhenCleanupFails(bool unexpected)
    {
        var session = new FakeSession("workspace-a", [Grant])
        {
            CleanupFailure = unexpected ? new InvalidOperationException("synthetic defect") : new WorkspacePersistenceException()
        };
        var owner = new FakeOwner(session);

        var result = await new RevokeSource().ExecuteAsync(session, owner, Grant, _ => Task.CompletedTask, TestContext.Current.CancellationToken);

        Assert.Equal(SourceRevocationCommitState.Confirmed, result.CommitState);
        Assert.Equal(SourceRevocationCleanupState.Pending, result.CleanupState);
        Assert.Equal(unexpected ? SourceRevocationFailureKind.Unexpected : SourceRevocationFailureKind.ExpectedPersistence,
            result.FailureKind);
        Assert.DoesNotContain(session.Grants, grant => grant.IsEnabled);
        Assert.Equal(new[] { "read-grants", "disable", "drain", "read-grants", "cleanup" }, session.Events);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAfterGrantCommitLeavesCleanupPending()
    {
        using var cancellation = new CancellationTokenSource();
        var session = new FakeSession("workspace-a", [Grant])
        {
            CleanupAction = () =>
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            }
        };
        var owner = new FakeOwner(session);

        var result = await new RevokeSource().ExecuteAsync(session, owner, Grant, _ => Task.CompletedTask, cancellation.Token);

        Assert.Equal(SourceRevocationCommitState.Confirmed, result.CommitState);
        Assert.Equal(SourceRevocationCleanupState.Pending, result.CleanupState);
        Assert.Equal(SourceRevocationFailureKind.Cancelled, result.FailureKind);
        Assert.DoesNotContain(session.Grants, grant => grant.IsEnabled);
    }

    [Fact]
    public async Task ExecuteAsync_RetryOfDisabledGrantIsIdempotentAndNeverDeletesAfterReauthorization()
    {
        var session = new FakeSession("workspace-a", [Grant with { IsEnabled = false }]);
        var owner = new FakeOwner(session);
        var useCase = new RevokeSource();

        var first = await useCase.ExecuteAsync(session, owner, Grant with { IsEnabled = false }, _ => Task.CompletedTask, TestContext.Current.CancellationToken);
        var second = await useCase.ExecuteAsync(session, owner, Grant with { IsEnabled = false }, _ => Task.CompletedTask, TestContext.Current.CancellationToken);
        Assert.Equal(SourceRevocationCommitState.AlreadyDisabled, first.CommitState);
        Assert.Equal(SourceRevocationCleanupState.Completed, first.CleanupState);
        Assert.Equal(SourceRevocationCleanupState.Completed, second.CleanupState);
        Assert.Equal(2, session.Events.Count(item => item == "cleanup"));

        var reauthorizedSession = new FakeSession("workspace-b", [Grant with { IsEnabled = false }]);
        var reauthorizedOwner = new FakeOwner(reauthorizedSession, _ =>
        {
            reauthorizedSession.SetEnabled(Grant.SourceId, true);
            return Task.CompletedTask;
        });
        var reauthorized = await useCase.ExecuteAsync(reauthorizedSession, reauthorizedOwner,
            Grant with { IsEnabled = false }, _ => Task.CompletedTask, TestContext.Current.CancellationToken);
        Assert.Equal(SourceRevocationCleanupState.SkippedAfterReauthorization, reauthorized.CleanupState);
        Assert.DoesNotContain("cleanup", reauthorizedSession.Events);
    }

    [Fact]
    public async Task ExecuteAsync_PreservesAdapterReauthorizationDecisionAfterApplicationPrecheck()
    {
        var session = new FakeSession("workspace-a", [Grant with { IsEnabled = false }]);
        session.CleanupAction = () => session.SetEnabled(Grant.SourceId, true);
        session.CleanupDisposition = SourceIndexCleanupDisposition.SkippedAfterReauthorization;
        var owner = new FakeOwner(session);

        var result = await new RevokeSource().ExecuteAsync(session, owner, Grant with { IsEnabled = false },
            _ => Task.CompletedTask, TestContext.Current.CancellationToken);

        Assert.Equal(SourceRevocationCleanupState.SkippedAfterReauthorization, result.CleanupState);
        Assert.Equal(SourceRevocationCommitState.AlreadyDisabled, result.CommitState);
        Assert.Contains(session.Grants, grant => grant.IsEnabled);
        Assert.Contains("cleanup", session.Events);
    }

    private sealed class FakeSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceSession
    {
        private readonly List<SourceGrant> _grants = grants.ToList();
        private int _grantReads;
        public string Id { get; } = id;
        public List<string> Events { get; } = [];
        public Exception? DisableFailure { get; init; }
        public bool MutateBeforeDisableFailure { get; init; }
        public int FailGrantReadNumber { get; init; }
        public Exception? CleanupFailure { get; init; }
        public Action? CleanupAction { get; set; }
        public SourceIndexCleanupDisposition CleanupDisposition { get; set; }
        public IReadOnlyList<SourceGrant> Grants => _grants;

        public void SetEnabled(string sourceId, bool enabled)
        {
            var index = _grants.FindIndex(grant => grant.SourceId == sourceId);
            if (index >= 0) _grants[index] = _grants[index] with { IsEnabled = enabled };
        }

        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default)
        {
            Events.Add("disable");
            if (MutateBeforeDisableFailure) SetEnabled(sourceId, false);
            if (DisableFailure is not null) throw DisableFailure;
            SetEnabled(sourceId, false);
            return Task.CompletedTask;
        }

        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default)
        {
            Events.Add("cleanup");
            CleanupAction?.Invoke();
            if (CleanupFailure is not null) throw CleanupFailure;
            return Task.FromResult(CleanupDisposition);
        }
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => Task.FromResult(BookmarkSaveStatus.SourceNotAuthorized);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BookmarkReference>>([]);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>([]);

        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            Events.Add("read-grants");
            if (!string.Equals(workspaceId, Id, StringComparison.Ordinal)) throw new SearchWorkspaceMismatchException();
            if (Interlocked.Increment(ref _grantReads) == FailGrantReadNumber) throw new WorkspacePersistenceException();
            return Task.FromResult<IReadOnlyList<SourceGrant>>(_grants.ToArray());
        }

        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken)
        { SetEnabled(sourceId, true); return Task.CompletedTask; }

        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(_grants.Where(grant => grant.IsEnabled).Select(grant => grant.SourceId).ToArray());

        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SearchHit>>([]);
    }

    private sealed class FakeOwner(IWorkspaceSession session, Func<string, Task>? drain = null) : IWorkspaceResources
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed => false;
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => true;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId)
        {
            ((FakeSession)Session).Events.Add("drain");
            return new ValueTask(drain?.Invoke(sourceId) ?? Task.CompletedTask);
        }
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
