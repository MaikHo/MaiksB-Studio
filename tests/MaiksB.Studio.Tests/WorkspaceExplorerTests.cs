using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Search;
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
            var committed = Assert.Single(await store.GetEnabledSourcesAsync());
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
            await a.RevokeSourceAsync(idA);
            Assert.Empty(await SearchScopeAsync(a, "revised"));
            Assert.Equal("preserve", await a.GetAsync("authoritative"));
        }
        finally { Directory.Delete(data, true); Directory.Delete(sourceA, true); Directory.Delete(sourceB, true); }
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
            Assert.NotNull(await store.GetEnabledSourcesAsync());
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
            Assert.Empty(await store.GetEnabledSourcesAsync());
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
            var grant = Assert.Single(await store.GetEnabledSourcesAsync());
            reconciler = new MarkdownSourceReconciler((ISourceIndexer)store, store.Id, grant, new MarkdownSourceScanner());
            await reconciler.ReconcileAsync();
            Assert.Single(await SearchScopeAsync(store, "initial"));

            await File.WriteAllTextAsync(Path.Combine(source, "note.md"), "updated content");
            reconciler.SignalForReconciliation(); reconciler.SignalForReconciliation();
            var afterDuplicateHints = await reconciler.ReconcileAsync();
            Assert.Equal(ScanStatus.Complete, afterDuplicateHints.Status);
            Assert.Empty(await SearchScopeAsync(store, "initial")); Assert.Single(await SearchScopeAsync(store, "updated"));

            await File.WriteAllTextAsync(Path.Combine(source, "unannounced.md"), "unannounced content");
            // Simulates a lost event: startup/manual reconciliation scans the same complete root.
            await reconciler.ReconcileAsync();
            Assert.Single(await SearchScopeAsync(store, "unannounced"));

            await File.WriteAllTextAsync(Path.Combine(source, "too-large.md"), "123456789");
            var limitedScanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 4));
            limited = new MarkdownSourceReconciler((ISourceIndexer)store, store.Id, grant, limitedScanner);
            var incomplete = await limited.ReconcileAsync();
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

    private static async Task<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>> SearchScopeAsync(WorkspaceStore store, string query, int limit = 20)
    {
        var scope = (await store.GetEnabledSourcesAsync()).Select(source => source.SourceId).ToArray();
        return await store.SearchAsync(store.Id, query, limit, scope, CancellationToken.None);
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
}
