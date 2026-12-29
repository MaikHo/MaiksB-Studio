using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Sources;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceExplorerTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ImportCommitsGrantSeparatelyAndReimportBuildsIndexAfterReopen()
    {
        var data = NewRoot(); var sourceRoot = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.md"), "separate boundary phrase");
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(data, workspaceId);
            var importer = new ImportMarkdownSource(new MarkdownSourceScanner());

            var first = await importer.ExecuteAsync(workspaceId.Value, data, sourceRoot, store, new FailingIndexer());

            Assert.Equal(SourceImportDisposition.GrantCommittedIndexPending, first.Disposition);
            var committed = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            Assert.Equal(sourceRoot, committed.Root);
            Assert.Empty(await SearchScopeAsync(store, "separate boundary"));

            store = await WorkspaceStore.OpenAsync(data, workspaceId);
            var retry = await importer.ExecuteAsync(workspaceId.Value, data, sourceRoot, store, store);

            Assert.Equal(SourceImportDisposition.AlreadyGrantedIndexed, retry.Disposition);
            var hit = Assert.Single(await SearchScopeAsync(store, "separate boundary"));
            Assert.Equal(committed.SourceId, hit.SourceId);
        }
        finally { Directory.Delete(data, true); Directory.Delete(sourceRoot, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RecognizedVersionTwoPairMigratesAndInitializesFts5()
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var id = WorkspaceId.Create(); var directory = Path.Combine(data, id.Value); Directory.CreateDirectory(directory);
            CreateVersionTwo(Path.Combine(directory, "workspace.sqlite"), id.Value, "workspace", "workspace_values");
            CreateVersionTwo(Path.Combine(directory, "index.sqlite"), id.Value, "index", "index_entries");
            var store = await WorkspaceStore.OpenAsync(data, id);
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "sqlite fts5 ready");
            var sourceId = Guid.NewGuid().ToString("N"); await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            Assert.Single(await SearchScopeAsync(store, "fts5"));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task FtsIsWorkspaceScopedRevisionBoundAndRevocationHidesBeforeCleanup()
    {
        var data = NewRoot(); var sourceA = NewRoot(); var sourceB = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sourceA, "same.md"), "cobalt notebook alpha");
            await File.WriteAllTextAsync(Path.Combine(sourceB, "same.md"), "cobalt notebook beta");
            var a = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var b = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            await a.SetAsync("authoritative", "preserve");
            var idA = Guid.NewGuid().ToString("N"); var idB = Guid.NewGuid().ToString("N");
            await a.GrantSourceAsync(idA, sourceA); await b.GrantSourceAsync(idB, sourceB);
            var scanA = await CompleteScan(sourceA);
            var scanB = await CompleteScan(sourceB);
            await a.IndexCompleteSourceAsync(idA, scanA); await b.IndexCompleteSourceAsync(idB, scanB);
            var hitsA = await SearchScopeAsync(a, "cobalt notebook"); var hitsB = await SearchScopeAsync(b, "cobalt notebook");
            Assert.Single(hitsA); Assert.Single(hitsB);
            Assert.NotEqual(hitsA[0].SourceId, hitsB[0].SourceId);
            Assert.Equal(Path.GetFileName(Path.GetDirectoryName(a.WorkspaceFilePath)!), hitsA[0].WorkspaceId);
            Assert.NotEqual(hitsA[0].Revision, hitsB[0].Revision);
            Assert.Contains("[cobalt]", hitsA[0].Snippet);
            await File.WriteAllTextAsync(Path.Combine(sourceA, "same.md"), "cobalt notebook revised");
            var changed = await CompleteScan(sourceA);
            await a.IndexCompleteSourceAsync(idA, changed);
            var revised = Assert.Single(await SearchScopeAsync(a, "revised"));
            Assert.NotEqual(hitsA[0].Revision, revised.Revision);

            await a.DisableSourceAsync(idA);
            using var interrupted = new CancellationTokenSource(); interrupted.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a.CleanupRevokedSourceAsync(idA, interrupted.Token));
            a = await WorkspaceStore.OpenAsync(data, WorkspaceId.Parse(await ReadWorkspaceId(a)));
            Assert.Empty(await SearchScopeAsync(a, "revised"));
            await a.GrantSourceAsync(idA, sourceA);
            Assert.Empty(await SearchScopeAsync(a, "revised"));
            var current = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(a));
            var owner = new WorkspaceResourcesFactory(new MarkdownSourceScanner()).Create(a, [current], CancellationToken.None);
            var stale = await new RevokeSource().ExecuteAsync(a, owner,
                new SourceGrant(idA, sourceA, true), _ => Task.CompletedTask);
            Assert.False(stale.ScopeMatched);
            var revoked = await new RevokeSource().ExecuteAsync(a, owner, current, _ => Task.CompletedTask);
            Assert.Equal(MaiksB.Studio.Core.Sources.SourceRevocationCleanupState.Completed, revoked.CleanupState);
            await owner.DisposeAsync();
            Assert.Empty(await SearchScopeAsync(a, "revised"));
            Assert.Equal("preserve", await a.GetAsync("authoritative"));
        }
        finally { Directory.Delete(data, true); Directory.Delete(sourceA, true); Directory.Delete(sourceB, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task PendingRevocationAfterRestartStaysHiddenAndRetryOnlyCleansItsWorkspaceSource()
    {
        var data = NewRoot(); var sourceA = NewRoot(); var sourceB = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sourceA, "a.md"), "revocation pending private marker");
            await File.WriteAllTextAsync(Path.Combine(sourceB, "b.md"), "other workspace preserved marker");
            var idA = WorkspaceId.Create(); var idB = WorkspaceId.Create();
            var a = await WorkspaceStore.OpenAsync(data, idA);
            var b = await WorkspaceStore.OpenAsync(data, idB);
            var sourceIdA = Guid.NewGuid().ToString("N"); var sourceIdB = Guid.NewGuid().ToString("N");
            await a.GrantSourceAsync(sourceIdA, sourceA);
            await b.GrantSourceAsync(sourceIdB, sourceB);
            await a.IndexCompleteSourceAsync(sourceIdA, await CompleteScan(sourceA));
            await b.IndexCompleteSourceAsync(sourceIdB, await CompleteScan(sourceB));
            await a.DisableSourceAsync(sourceIdA); // Simulates the grant commit followed by an interrupted cleanup.

            a = await WorkspaceStore.OpenAsync(data, idA);
            b = await WorkspaceStore.OpenAsync(data, idB);
            Assert.Empty(await SearchScopeAsync(a, "private marker"));
            Assert.Equal(sourceIdB, Assert.Single(await SearchScopeAsync(b, "preserved marker")).SourceId);

            var session = (IWorkspaceSession)a;
            var disabled = Assert.Single(await session.GetSourceGrantsAsync(idA.Value, CancellationToken.None), grant => !grant.IsEnabled);
            var owner = new WorkspaceResourcesFactory(new MarkdownSourceScanner()).Create(a, [], CancellationToken.None);
            var useCase = new RevokeSource();
            var retry = await useCase.ExecuteAsync(session, owner, disabled, _ => Task.CompletedTask);
            var repeatedRetry = await useCase.ExecuteAsync(session, owner, disabled, _ => Task.CompletedTask);
            await owner.DisposeAsync();

            Assert.Equal(SourceRevocationCommitState.AlreadyDisabled, retry.CommitState);
            Assert.Equal(SourceRevocationCleanupState.Completed, retry.CleanupState);
            Assert.Equal(SourceRevocationCleanupState.Completed, repeatedRetry.CleanupState);
            Assert.Empty(await SearchScopeAsync(a, "private marker"));
            Assert.Equal(sourceIdB, Assert.Single(await SearchScopeAsync(b, "preserved marker")).SourceId);
        }
        finally { Directory.Delete(data, true); Directory.Delete(sourceA, true); Directory.Delete(sourceB, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CleanupAfterReauthorizationDoesNotDeleteTheNewIndex()
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(data, id);
            var sourceId = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "old authorization content");
            await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            await store.DisableSourceAsync(sourceId);
            await store.GrantSourceAsync(sourceId, source); // Reactivation clears old rows before enabling the same immutable ID.
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "new authorization content");
            var renewed = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            Assert.Equal(SourceReconciliationDisposition.Indexed,
                (await new ReconcileSource(new MarkdownSourceScanner()).ExecuteAsync(store, store.Id, renewed)).Disposition);

            await store.CleanupRevokedSourceAsync(sourceId);

            Assert.Equal(sourceId, Assert.Single(await SearchScopeAsync(store, "new authorization")).SourceId);
            Assert.Empty(await SearchScopeAsync(store, "old authorization"));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task FailedSourceDrainRemainsUnconfirmedRetryableAndDoesNotBlockOtherSources()
    {
        var data = NewRoot(); var sourceA = NewRoot(); var sourceB = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sourceA, "a.md"), "drain pending marker");
            await File.WriteAllTextAsync(Path.Combine(sourceB, "b.md"), "independent source marker");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceIdA = Guid.NewGuid().ToString("N"); var sourceIdB = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceIdA, sourceA); await store.GrantSourceAsync(sourceIdB, sourceB);
            await store.IndexCompleteSourceAsync(sourceIdA, await CompleteScan(sourceA));
            await store.IndexCompleteSourceAsync(sourceIdB, await CompleteScan(sourceB));
            var grantA = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store), grant => grant.SourceId == sourceIdA);
            var grantB = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store), grant => grant.SourceId == sourceIdB);
            var drains = new Dictionary<string, AsyncDrainFailureReconciler>(StringComparer.Ordinal);
            var owner = new WorkspaceResourcesFactory(new MarkdownSourceScanner(), (_, grant, _) =>
            {
                var reconciler = new AsyncDrainFailureReconciler(failuresRemaining: grant.SourceId == sourceIdA ? 2 : 0);
                drains.Add(grant.SourceId, reconciler);
                return reconciler;
            }).Create(store, [grantA, grantB], CancellationToken.None);
            var useCase = new RevokeSource();

            var first = await useCase.ExecuteAsync(store, owner, grantA, _ => Task.CompletedTask);
            var second = await useCase.ExecuteAsync(store, owner, grantA with { IsEnabled = false }, _ => Task.CompletedTask);
            var otherSource = await useCase.ExecuteAsync(store, owner, grantB, _ => Task.CompletedTask);

            Assert.Equal(SourceRevocationCommitState.Confirmed, first.CommitState);
            Assert.Equal(SourceRevocationCleanupState.QuiescenceUnconfirmed, first.CleanupState);
            Assert.Equal(SourceRevocationCleanupState.QuiescenceUnconfirmed, second.CleanupState);
            Assert.Equal(SourceRevocationCleanupState.Completed, otherSource.CleanupState);
            Assert.Equal(2, drains[sourceIdA].DisposeAsyncCalls);
            Assert.Equal(0, drains[sourceIdB].FailuresRemaining);
            Assert.True(await CountSourceIndexRowsAsync(store, sourceIdA) > 0);
            Assert.Equal(0, await CountSourceIndexRowsAsync(store, sourceIdB));

            drains[sourceIdA].FailuresRemaining = 0;
            var retry = await useCase.ExecuteAsync(store, owner, grantA with { IsEnabled = false }, _ => Task.CompletedTask);
            Assert.Equal(SourceRevocationCleanupState.Completed, retry.CleanupState);
            Assert.Equal(0, await CountSourceIndexRowsAsync(store, sourceIdA));
            await owner.DisposeAsync();
        }
        finally { Directory.Delete(data, true); Directory.Delete(sourceA, true); Directory.Delete(sourceB, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task FailedDrainPublishesFailureOnlyAfterSharedOwnerLockIsReleased()
    {
        var data = NewRoot(); var sourceA = NewRoot(); var sourceB = NewRoot();
        ControlledDrainReconciler? failing = null;
        ControlledDrainReconciler? lockHolder = null;
        IWorkspaceResources? owner = null;
        Task? failedDrain = null;
        Task? blockedDrain = null;
        Task? retryDrain = null;
        Task? ownerDisposeTask = null;
        var cleanupComplete = true;
        Exception? primaryFailure = null;
        var cleanupFailures = new List<Exception>();
        try
        {
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceIdA = Guid.NewGuid().ToString("N"); var sourceIdB = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceIdA, sourceA); await store.GrantSourceAsync(sourceIdB, sourceB);
            var grants = await WorkspaceTestGrantReader.ReadEnabledAsync(store);
            var grantA = Assert.Single(grants, grant => grant.SourceId == sourceIdA);
            var grantB = Assert.Single(grants, grant => grant.SourceId == sourceIdB);
            failing = new ControlledDrainReconciler(failFirstAsyncDispose: true);
            lockHolder = new ControlledDrainReconciler(blockSynchronousDispose: true);
            owner = new WorkspaceResourcesFactory(new MarkdownSourceScanner(), (_, grant, _) =>
                grant.SourceId == sourceIdA ? failing! : lockHolder!).Create(store, [grantA, grantB], CancellationToken.None);

            failedDrain = owner.StopAndDrainSourceAsync(sourceIdA).AsTask();
            await failing.AsyncDisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            blockedDrain = Task.Run(async () => await owner.StopAndDrainSourceAsync(sourceIdB));
            await lockHolder.SynchronousDisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            failing.FailNextAsyncDispose.TrySetResult();
            await failing.AsyncDisposeFailureIssued.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // This is a bounded negative observation, not a deterministic scheduling barrier:
            // production has no signal after its catch and before it publishes completion.
            var negativeProbe = Task.Delay(TimeSpan.FromMilliseconds(100));
            var firstCompletion = await Task.WhenAny(failedDrain, negativeProbe);
            Assert.True(ReferenceEquals(negativeProbe, firstCompletion),
                "The failed drain published completion during the bounded negative observation while the owner lock was held.");
            Assert.False(failedDrain.IsCompleted);

            lockHolder.ReleaseSynchronousDispose.TrySetResult();
            await Assert.ThrowsAsync<IOException>(() => failedDrain.WaitAsync(TimeSpan.FromSeconds(5)));
            failedDrain = null; // The injected drain failure was observed and asserted above.
            await blockedDrain.WaitAsync(TimeSpan.FromSeconds(5));

            retryDrain = owner.StopAndDrainSourceAsync(sourceIdA).AsTask();
            await retryDrain.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, failing.DisposeAsyncCalls);
            ownerDisposeTask = owner.DisposeAsync().AsTask();
            await ownerDisposeTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception error) { primaryFailure = error; throw; }
        finally
        {
            failing?.FailNextAsyncDispose.TrySetResult();
            lockHolder?.ReleaseSynchronousDispose.TrySetResult();
            if (failedDrain is not null) cleanupComplete &= await FinishCleanupWithinAsync(failedDrain, cleanupFailures);
            if (blockedDrain is not null) cleanupComplete &= await FinishCleanupWithinAsync(blockedDrain, cleanupFailures);
            if (retryDrain is not null) cleanupComplete &= await FinishCleanupWithinAsync(retryDrain, cleanupFailures);
            if (owner is not null)
            {
                ownerDisposeTask ??= owner.DisposeAsync().AsTask();
                cleanupComplete &= await FinishCleanupWithinAsync(ownerDisposeTask, cleanupFailures);
            }
            if (cleanupFailures.Count > 0 && primaryFailure is null)
                throw new AggregateException("Bounded cleanup failed in the failed-drain test.", cleanupFailures);
            if (cleanupComplete)
            {
                TryDeleteTestDirectory(data); TryDeleteTestDirectory(sourceA); TryDeleteTestDirectory(sourceB);
            }
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SuccessfulDrainClearsPendingStateBeforeReactivationRecreatesReconciler()
    {
        var data = NewRoot(); var sourceRoot = NewRoot();
        IWorkspaceResources? owner = null;
        ControlledDrainReconciler? firstReconciler = null;
        Task? stop = null;
        Task? ownerDisposeTask = null;
        var cleanupComplete = true;
        Exception? primaryFailure = null;
        var cleanupFailures = new List<Exception>();
        try
        {
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, sourceRoot);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            var created = new List<ControlledDrainReconciler>();
            var secondActivation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            owner = new WorkspaceResourcesFactory(new MarkdownSourceScanner(), (_, _, _) =>
            {
                var isSecond = created.Count > 0;
                var reconciler = new ControlledDrainReconciler(blockFirstAsyncDispose: !isSecond,
                    onActivated: isSecond ? () => secondActivation.TrySetResult() : null);
                created.Add(reconciler);
                return reconciler;
            }).Create(store, [grant], CancellationToken.None);
            firstReconciler = created[0];
            owner.Activate();

            stop = owner.StopWatchersAsync().AsTask();
            await created[0].AsyncDisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(owner.TryAddReconciler(grant));
            owner.Activate();
            created[0].ReleaseAsyncDispose.TrySetResult();

            await stop.WaitAsync(TimeSpan.FromSeconds(5));
            await secondActivation.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(created[1], owner.GetReconciler(sourceId));
            ownerDisposeTask = owner.DisposeAsync().AsTask();
            await ownerDisposeTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception error) { primaryFailure = error; throw; }
        finally
        {
            firstReconciler?.ReleaseAsyncDispose.TrySetResult();
            if (stop is not null) cleanupComplete &= await FinishCleanupWithinAsync(stop, cleanupFailures);
            if (owner is not null)
            {
                ownerDisposeTask ??= owner.DisposeAsync().AsTask();
                cleanupComplete &= await FinishCleanupWithinAsync(ownerDisposeTask, cleanupFailures);
            }
            if (cleanupFailures.Count > 0 && primaryFailure is null)
                throw new AggregateException("Bounded cleanup failed in the reactivation test.", cleanupFailures);
            if (cleanupComplete)
            {
                TryDeleteTestDirectory(data); TryDeleteTestDirectory(sourceRoot);
            }
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task AdapterReportsReauthorizationBetweenCorePrecheckAndIndexCleanup()
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "old indexed grant");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            var racingSession = new ReauthorizingCleanupSession(store, sourceId, source);
            var owner = new WorkspaceResourcesFactory(new MarkdownSourceScanner()).Create(racingSession, [grant], CancellationToken.None);

            var result = await new RevokeSource().ExecuteAsync(racingSession, owner, grant, _ => Task.CompletedTask);

            Assert.True(racingSession.ReauthorizedDuringCleanup);
            Assert.Equal(SourceRevocationCleanupState.SkippedAfterReauthorization, result.CleanupState);
            Assert.Equal(sourceId, Assert.Single(await SearchScopeAsync(store, "fresh authorization")).SourceId);
            await owner.DisposeAsync();
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task IncompleteScanCannotReplaceAndQueryBoundsAreEnforced()
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "persistent phrase " + new string('x', 1000));
            var id = WorkspaceId.Create(); var store = await WorkspaceStore.OpenAsync(data, id); var sourceId = Guid.NewGuid().ToString("N");
            await store.SetAsync("user-note", "must-survive-index-rebuild");
            await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            var partial = new MarkdownScanResult(ScanStatus.Incomplete, Array.Empty<MarkdownDocument>(), "test", Path.GetFullPath(source));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.IndexCompleteSourceAsync(sourceId, partial));
            Assert.True(Assert.Single(await SearchScopeAsync(store, "persistent")).Snippet.Length <= 320);
            await Assert.ThrowsAsync<ArgumentException>(() => SearchScopeAsync(store, "cobalt*"));
            await Assert.ThrowsAsync<ArgumentException>(() => SearchScopeAsync(store, new string('a', 129)));
            await Assert.ThrowsAsync<ArgumentException>(() => SearchScopeAsync(store, "one two three four five six seven eight nine"));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => SearchScopeAsync(store, "persistent", 51));
            await store.RebuildIndexAsync();
            Assert.Empty(await SearchScopeAsync(store, "persistent"));
            Assert.Equal("must-survive-index-rebuild", await store.GetAsync("user-note"));
            Assert.NotNull(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData(318)]
    [InlineData(319)]
    [InlineData(320)]
    public async Task SearchSnippetLimitPreservesCompleteUnicodeScalars(int prefixLength)
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var content = new string('x', prefixLength) + "😀 target";
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), content);
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));

            var hit = Assert.Single(await SearchScopeAsync(store, "target"));
            Assert.Contains("[target]", hit.Snippet);
            Assert.StartsWith("…", hit.Snippet);
            Assert.InRange(hit.Snippet.Length, 1, 320);
            Assert.Equal(DocumentRevision.Compute(content), hit.Revision);
            Assert.Equal(content, await File.ReadAllTextAsync(Path.Combine(source, "note.md")));
            var utf8 = new System.Text.UTF8Encoding(false, true);
            Assert.Equal(hit.Snippet, utf8.GetString(utf8.GetBytes(hit.Snippet)));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("")]
    [InlineData("\uFDD0")]
    [InlineData("\uFDD1")]
    public async Task SearchSnippetDoesNotTreatLiteralBracketsOrInternalMarkersAsMatches(string literalMarker)
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var content = literalMarker + "[decoy] " + new string('x', 500) + " target";
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), content);
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            var hit = Assert.Single(await SearchScopeAsync(store, "target"));
            Assert.InRange(hit.Snippet.Length, 1, 320);
            Assert.Equal(DocumentRevision.Compute(content), hit.Revision);
            Assert.Equal(content, await File.ReadAllTextAsync(Path.Combine(source, "note.md")));
            if (literalMarker.Length == 0)
            {
                Assert.StartsWith("…", hit.Snippet);
                Assert.Contains("[target]", hit.Snippet);
                Assert.DoesNotContain("[decoy]", hit.Snippet);
            }
            else
            {
                // Source collisions preserve the previous bounded literal excerpt and do not
                // fabricate a match location from document-supplied marker characters.
                Assert.Equal(content[..320], hit.Snippet);
                Assert.Contains(literalMarker, hit.Snippet);
            }
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("0 ", "")]
    [InlineData("1 ", "")]
    [InlineData("0 ", "\uFDD0 ")]
    [InlineData("1 ", "\uFDD1 ")]
    public async Task SearchSnippetSqlTrustTagIsNotVisibleOrTakenFromSource(string prefix, string literalMarker)
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var content = prefix + literalMarker + "target";
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), content);
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            var hit = Assert.Single(await SearchScopeAsync(store, "target"));
            Assert.Equal(prefix + literalMarker + "[target]", hit.Snippet);
            Assert.Equal(DocumentRevision.Compute(content), hit.Revision);
            Assert.Equal(content, await File.ReadAllTextAsync(Path.Combine(source, "note.md")));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SearchScopesAuthorizedSourcesBeforeApplyingResultLimit()
    {
        var data = NewRoot(); var stale = NewRoot(); var allowed = NewRoot();
        try
        {
            for (var i = 0; i < 30; i++)
                await File.WriteAllTextAsync(Path.Combine(stale, $"stale-{i:D2}.md"), "opal scope sentinel stale");
            await File.WriteAllTextAsync(Path.Combine(allowed, "allowed.md"), "opal scope sentinel allowed");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var staleId = Guid.NewGuid().ToString("N"); var allowedId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(staleId, stale); await store.GrantSourceAsync(allowedId, allowed);
            await store.IndexCompleteSourceAsync(staleId, await CompleteScan(stale));
            await store.IndexCompleteSourceAsync(allowedId, await CompleteScan(allowed));
            await store.DisableSourceAsync(staleId); // Deliberately leave its thirty derived rows behind.

            var hits = await store.SearchAsync(store.Id, "opal scope sentinel", 1, [staleId, allowedId], CancellationToken.None);
            var hit = Assert.Single(hits);
            Assert.Equal(allowedId, hit.SourceId);
            Assert.Equal("allowed.md", hit.RelativePath);
            Assert.Empty(await store.SearchAsync(store.Id, "opal scope sentinel", 1, Array.Empty<string>(), CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.SearchAsync(store.Id, "invalid*query", 1, Array.Empty<string>(), CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                store.SearchAsync(store.Id, "valid query", 0, Array.Empty<string>(), CancellationToken.None));
            await Assert.ThrowsAsync<SearchWorkspaceMismatchException>(() =>
                store.SearchAsync("another-workspace", "opal scope sentinel", 1, [allowedId], CancellationToken.None));
        }
        finally { Directory.Delete(data, true); Directory.Delete(stale, true); Directory.Delete(allowed, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SearchRevalidatesGrantAfterFtsReadBeforeReturningHit()
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "revocation window sentinel");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            await store.IndexCompleteSourceAsync(sourceId, await CompleteScan(source));
            Assert.Single(await store.SearchAsync(store.Id, "revocation window", 20, [sourceId], CancellationToken.None));

            var revalidated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            store.SearchQueryCompletedOverride = async cancellationToken =>
            {
                await store.DisableSourceAsync(sourceId, cancellationToken);
                revalidated.TrySetResult();
            };

            var hits = await store.SearchAsync(store.Id, "revocation window", 20, [sourceId], CancellationToken.None);

            await revalidated.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Empty(hits);
            Assert.Empty(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DuplicateHintsAndLostHintsConvergeWithoutDeletingOnIncompleteScan()
    {
        var data = NewRoot(); var source = NewRoot();
        MarkdownSourceReconciler? reconciler = null; MarkdownSourceReconciler? limited = null;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "initial content");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create()); var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            var reconciliation = new ReconcileSource(new MarkdownSourceScanner());
            reconciler = new MarkdownSourceReconciler(store, grant, reconciliation);
            var initial = await reconciler.ReconcileAsync(grant);
            Assert.Equal(SourceReconciliationDisposition.Indexed, initial.Disposition);
            Assert.Single(await SearchScopeAsync(store, "initial"));

            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "updated content");
            reconciler.SignalForReconciliation(); reconciler.SignalForReconciliation();
            var afterDuplicateHints = await reconciler.ReconcileAsync(grant);
            Assert.Equal(SourceReconciliationDisposition.Indexed, afterDuplicateHints.Disposition);
            Assert.Equal(ScanStatus.Complete, afterDuplicateHints.Status);
            Assert.Empty(await SearchScopeAsync(store, "initial")); Assert.Single(await SearchScopeAsync(store, "updated"));

            await File.WriteAllTextAsync(Path.Combine(source, "unannounced.md"), "unannounced content");
            // Simulates a lost event: startup/manual reconciliation scans the same complete root.
            await reconciler.ReconcileAsync(grant);
            Assert.Single(await SearchScopeAsync(store, "unannounced"));

            await File.WriteAllTextAsync(Path.Combine(source, "too-large.md"), "123456789");
            var limitedScanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 4));
            limited = new MarkdownSourceReconciler(store, grant, new ReconcileSource(limitedScanner));
            var incomplete = await limited.ReconcileAsync(grant);
            Assert.Equal(SourceReconciliationDisposition.ScanRejected, incomplete.Disposition);
            Assert.Empty(incomplete.Documents);
            Assert.Equal(ScanStatus.Incomplete, incomplete.Status);
            Assert.Single(await SearchScopeAsync(store, "unannounced"));
        }
        finally
        {
            if (limited is not null) await limited.DisposeAsync();
            if (reconciler is not null) await reconciler.DisposeAsync();
            Directory.Delete(data, true); Directory.Delete(source, true);
        }
    }

    [Theory]
    [InlineData(ScanStatus.Incomplete)]
    [InlineData(ScanStatus.Failed)]
    [Trait("Suite", "Integration")]
    public async Task NonCompleteReconciliationPreservesPreviouslyIndexedRows(ScanStatus status)
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            await store.IndexCompleteSourceAsync(sourceId, new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("old.md", "legacy marker preexistingdocument")], SourcePath: source));

            var scanner = new FixedResultScanner(new MarkdownScanResult(status,
                [new MarkdownDocument("partial.md", "partial marker rejecteddocument")], "synthetic", source));
            var result = await new ReconcileSource(scanner).ExecuteAsync(store, store.Id, grant);

            Assert.Equal(SourceReconciliationDisposition.ScanRejected, result.Disposition);
            Assert.Empty(result.Documents);
            var oldHit = Assert.Single(await SearchScopeAsync(store, "preexistingdocument"));
            Assert.Contains("[preexistingdocument]", oldHit.Snippet);
            Assert.Empty(await SearchScopeAsync(store, "rejecteddocument"));
            Assert.Equal(grant, Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store)));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CompleteReconciliationReplacesPreviouslyIndexedRows()
    {
        var data = NewRoot(); var source = NewRoot();
        try
        {
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            await store.IndexCompleteSourceAsync(sourceId, new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("old.md", "legacy marker preexistingdocument")], SourcePath: source));

            var scanner = new FixedResultScanner(new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("new.md", "replacement marker completedocument")], SourcePath: source));
            var result = await new ReconcileSource(scanner).ExecuteAsync(store, store.Id, grant);

            Assert.Equal(SourceReconciliationDisposition.Indexed, result.Disposition);
            Assert.Equal("completedocument", Assert.Single(result.Documents).Content.Split(' ').Last());
            Assert.Empty(await SearchScopeAsync(store, "preexistingdocument"));
            var newHit = Assert.Single(await SearchScopeAsync(store, "completedocument"));
            Assert.Contains("[completedocument]", newHit.Snippet);
            Assert.Equal(grant, Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store)));
        }
        finally { Directory.Delete(data, true); Directory.Delete(source, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SqliteGrantChangedDuringBoundedReconciliationPreservesPreviousIndexRows()
    {
        var data = NewRoot();
        var source = NewRoot();
        MarkdownSourceReconciler? reconciler = null;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "previous indexed phrase");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            await store.IndexCompleteSourceAsync(sourceId, await new MarkdownSourceScanner().ScanAsync(source));
            var rowsBefore = await CountIndexedRowsAsync(data, store.Id, sourceId);
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "replacement phrase");
            var scanner = new ActionAfterScanScanner(new MarkdownSourceScanner(), () => store.DisableSourceAsync(sourceId));
            reconciler = new MarkdownSourceReconciler(store, grant, new ReconcileSource(scanner));

            var result = await reconciler.ReconcileAsync(grant);

            Assert.Equal(SourceReconciliationDisposition.NotAuthorized, result.Disposition);
            Assert.Empty(result.Documents);
            Assert.Equal(rowsBefore, await CountIndexedRowsAsync(data, store.Id, sourceId));
            Assert.Empty(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
        }
        finally
        {
            if (reconciler is not null) await reconciler.DisposeAsync();
            Directory.Delete(data, true);
            Directory.Delete(source, true);
        }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task WatcherNoticesKeepTheGenerationCapturedBeforeAnInFlightScan()
    {
        var data = NewRoot();
        var source = NewRoot();
        MarkdownSourceReconciler? reconciler = null;
        var scanned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "background observation");
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, source);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            var scanner = new ActionAfterScanScanner(new MarkdownSourceScanner(), async () =>
            {
                if (Interlocked.Increment(ref calls) != 1) return;
                scanned.TrySetResult();
                await release.Task.WaitAsync(limit.Token);
            });
            reconciler = new MarkdownSourceReconciler(store, grant, new ReconcileSource(scanner));
            var notices = System.Threading.Channels.Channel.CreateUnbounded<BackgroundReconciliationNotice>();
            reconciler.BackgroundReconciled += _ => throw new InvalidOperationException("Synthetic observer failure");
            reconciler.BackgroundReconciled += notice => notices.Writer.TryWrite(notice);
            reconciler.Activate();
            var first = Assert.IsType<long>(reconciler.RequestCatchUp());
            await scanned.Task.WaitAsync(limit.Token);
            var second = Assert.IsType<long>(reconciler.RequestCatchUp());
            Assert.True(second > first);
            release.TrySetResult();
            var earlier = await notices.Reader.ReadAsync(limit.Token);
            Assert.Equal(first, earlier.RequestedGeneration);
            Assert.Equal(SourceReconciliationDisposition.Indexed, earlier.Result.Disposition);
            var later = await notices.Reader.ReadAsync(limit.Token);
            Assert.True(later.RequestedGeneration >= second);
            Assert.Equal(SourceReconciliationDisposition.Indexed, later.Result.Disposition);
        }
        finally
        {
            release.TrySetResult();
            if (reconciler is not null) await reconciler.DisposeAsync();
            Directory.Delete(data, true);
            Directory.Delete(source, true);
        }
    }

    private static async Task<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>> SearchScopeAsync(WorkspaceStore store, string query, int limit = 20)
    {
        var scope = (await WorkspaceTestGrantReader.ReadEnabledAsync(store)).Select(source => source.SourceId).ToArray();
        return await store.SearchAsync(store.Id, query, limit, scope, CancellationToken.None);
    }

    private static async Task<long> CountIndexedRowsAsync(string dataRoot, string workspaceId, string sourceId)
    {
        var indexPath = Path.Combine(dataRoot, workspaceId, "index.sqlite");
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = indexPath, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM search_fts WHERE source_id=$id;";
        command.Parameters.AddWithValue("$id", sourceId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class ActionAfterScanScanner(IMarkdownSourceScanner inner, Func<Task> afterScan) : IMarkdownSourceScanner
    {
        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            var result = await inner.ScanAsync(root, cancellationToken, inspectedEntries);
            await afterScan();
            return result;
        }
    }

    private sealed class FixedResultScanner(MarkdownScanResult result) : IMarkdownSourceScanner
    {
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null) => Task.FromResult(result);
    }

    private static async Task<long> CountSourceIndexRowsAsync(WorkspaceStore store, string sourceId)
    {
        var indexPath = Path.Combine(Path.GetDirectoryName(store.WorkspaceFilePath)!, "index.sqlite");
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = indexPath, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM search_fts WHERE source_id=$id;";
        command.Parameters.AddWithValue("$id", sourceId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var full = Path.GetFullPath(root); var current = Path.GetPathRoot(full)!;
        foreach (var part in Path.GetRelativePath(current, full).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            var info = new DirectoryInfo(current);
            if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target) current = target.FullName;
        }
        return current;
    }

    private static async Task<MarkdownScanResult> CompleteScan(string root)
    {
        var markdownPath = Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories).First();
        if (!OperatingSystem.IsWindows())
        {
            var recognized = NativeUnixFileType.TryGetKind(markdownPath, out var nativeKind);
            Assert.True(recognized && nativeKind == NativeUnixFileType.RegularFile,
                $"Native file kind was recognized={recognized}, kind=0x{nativeKind:x}, architecture={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}.");
        }
        var result = await new MarkdownSourceScanner().ScanAsync(root);
        Assert.True(result.Status == ScanStatus.Complete, $"Synthetic root scan returned {result.Status}: {result.ErrorCode}.");
        return result;
    }

    private static async Task<bool> FinishCleanupWithinAsync(Task task, ICollection<Exception> cleanupFailures)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            return true;
        }
        catch (Exception error)
        {
            cleanupFailures.Add(error);
            // Faulted tasks are finished too; only a timeout leaves cleanup unsafe to continue.
            return task.IsCompleted;
        }
    }

    private static void TryDeleteTestDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* Preserve the test's primary failure if bounded cleanup could not remove a temporary root. */ }
    }

    private static void CreateVersionTwo(string path, string id, string role, string dataTable)
    {
        using var connection = SqliteTestConnectionFactory.Open(path); connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE TABLE workspace_identity(id TEXT NOT NULL,kind TEXT NOT NULL); CREATE TABLE {dataTable}(key TEXT PRIMARY KEY NOT NULL,value TEXT NOT NULL); INSERT INTO workspace_identity(id,kind) VALUES($id,$role); PRAGMA user_version=2;";
        command.Parameters.AddWithValue("$id", id); command.Parameters.AddWithValue("$role", role); command.ExecuteNonQuery();
    }

    // File path is a stable workspace identity source only in this synthetic test fixture.
    private static Task<string> ReadWorkspaceId(WorkspaceStore store) => Task.FromResult(Path.GetFileName(Path.GetDirectoryName(store.WorkspaceFilePath)!));

    private sealed class FailingIndexer : ISourceIndexer
    {
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken) => throw new IOException("synthetic index failure");
    }

    private sealed class AsyncDrainFailureReconciler(int failuresRemaining) : ISourceReconciler
    {
        public int FailuresRemaining { get; set; } = failuresRemaining;
        public int DisposeAsyncCalls { get; private set; }
        public void Activate() { }
        public Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceReconciliationResult(SourceReconciliationDisposition.Indexed,
                new MarkdownScanResult(ScanStatus.Complete, Array.Empty<MarkdownDocument>(), SourcePath: expectedGrant.Root)));
        public void Dispose() { }
        public async ValueTask DisposeAsync()
        {
            DisposeAsyncCalls++;
            await Task.Yield();
            if (FailuresRemaining > 0) { FailuresRemaining--; throw new IOException("synthetic async drain failure"); }
        }
    }

    private sealed class ControlledDrainReconciler(bool blockSynchronousDispose = false, bool failFirstAsyncDispose = false,
        bool blockFirstAsyncDispose = false, Action? onActivated = null) : ISourceReconciler
    {
        public TaskCompletionSource AsyncDisposeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FailNextAsyncDispose { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AsyncDisposeFailureIssued { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SynchronousDisposeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSynchronousDispose { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseAsyncDispose { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DisposeAsyncCalls { get; private set; }
        public bool WasActivated { get; private set; }
        public void Activate() { WasActivated = true; onActivated?.Invoke(); }
        public Task<SourceReconciliationResult> ReconcileAsync(SourceGrant expectedGrant, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceReconciliationResult(SourceReconciliationDisposition.Indexed,
                new MarkdownScanResult(ScanStatus.Complete, Array.Empty<MarkdownDocument>(), SourcePath: expectedGrant.Root)));
        public void Dispose()
        {
            if (!blockSynchronousDispose) return;
            SynchronousDisposeStarted.TrySetResult();
            ReleaseSynchronousDispose.Task.GetAwaiter().GetResult();
        }
        public async ValueTask DisposeAsync()
        {
            DisposeAsyncCalls++;
            AsyncDisposeStarted.TrySetResult();
            if (blockFirstAsyncDispose && DisposeAsyncCalls == 1) await ReleaseAsyncDispose.Task;
            if (failFirstAsyncDispose && DisposeAsyncCalls == 1)
            {
                await FailNextAsyncDispose.Task;
                AsyncDisposeFailureIssued.TrySetResult();
                throw new IOException("synthetic controlled drain failure");
            }
        }
    }

    private sealed class ReauthorizingCleanupSession(WorkspaceStore inner, string sourceId, string sourceRoot) : IWorkspaceSession, IWorkspaceIndexWriteRetirement
    {
        public bool ReauthorizedDuringCleanup { get; private set; }
        public string Id => inner.Id;
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) => inner.GetIndexedSourceIdsAsync(workspaceId, cancellationToken);
        public Task DisableSourceAsync(string id, CancellationToken cancellationToken = default) => inner.DisableSourceAsync(id, cancellationToken);
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string id, CancellationToken cancellationToken = default) => ReauthorizeThenCleanAsync(id, cancellationToken);
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) => ((ISourceGrantStore)inner).GetSourceGrantsAsync(workspaceId, cancellationToken);
        public Task GrantSourceAsync(string workspaceId, string id, string root, CancellationToken cancellationToken) => ((ISourceGrantStore)inner).GrantSourceAsync(workspaceId, id, root, cancellationToken);
        public Task IndexCompleteSourceAsync(string workspaceId, string id, MarkdownScanResult scan, CancellationToken cancellationToken) => ((ISourceIndexer)inner).IndexCompleteSourceAsync(workspaceId, id, scan, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => inner.GetEnabledSourceIdsAsync(workspaceId, cancellationToken);
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit, IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => inner.SearchAsync(workspaceId, query, limit, sourceScope, cancellationToken);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => inner.SaveBookmarkAsync(reference, cancellationToken);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => inner.ListBookmarksAsync(workspaceId, cancellationToken);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string bookmarkSourceId, string relativePath, CancellationToken cancellationToken = default) => inner.RemoveBookmarkAsync(workspaceId, bookmarkSourceId, relativePath, cancellationToken);
        void IWorkspaceIndexWriteRetirement.RetireIndexWrites() => ((IWorkspaceIndexWriteRetirement)inner).RetireIndexWrites();

        private async Task<SourceIndexCleanupDisposition> ReauthorizeThenCleanAsync(string id, CancellationToken cancellationToken)
        {
            Assert.Equal(sourceId, id);
            await inner.GrantSourceAsync(sourceId, sourceRoot, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.md"), "fresh authorization survives");
            var renewed = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(inner));
            Assert.Equal(SourceReconciliationDisposition.Indexed,
                (await new ReconcileSource(new MarkdownSourceScanner()).ExecuteAsync(inner, inner.Id, renewed, cancellationToken)).Disposition);
            ReauthorizedDuringCleanup = true;
            return await inner.CleanupRevokedSourceAsync(id, cancellationToken);
        }
    }
}
