using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Sources;
using Xunit;

namespace MaiksB.Studio.Tests;

public sealed class PlainTextSourceTests
{
    [Fact, Trait("Suite", "Integration")]
    public async Task RegrantAfterReopenRejectsOldScopeAndLateScanAtPublication()
    {
        using var fixture = new TestDirectory();
        var data = Path.Combine(fixture.Path, "data");
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var path = Path.Combine(root, "ok.md");
        File.WriteAllText(path, "oldmarker");
        File.WriteAllText(Path.Combine(root, "other.txt"), "txtmarker");
        File.WriteAllText(Path.Combine(root, "credentials.txt"), "private");
        var id = WorkspaceId.Create();
        var store = await WorkspaceStore.OpenAsync(data, id);
        var scanner = new MarkdownSourceScanner();
        var import = new ImportMarkdownSource(scanner);
        Task<SourceImportResult> Import(SourceFormats formats) =>
            import.ExecuteAsync(store.Id, data, root, store, store, formats: formats);
        Assert.Equal(SourceImportDisposition.ScanRejected, (await Import((SourceFormats)7)).Disposition);
        Assert.Empty(await store.ReadEnabledGrantsForTestAsync());
        var first = await Import(SourceFormats.Markdown);
        Assert.Equal("ok.md", Assert.Single(first.Documents).RelativePath);
        var old = Assert.IsType<SourceGrant>(first.Grant);
        var scan = (await scanner.ScanAsync(root)) with { Grant = old, WorkspaceId = store.Id };
        Assert.Equal(SourceImportDisposition.ScanRejected, (await Import(SourceFormats.MarkdownAndText)).Disposition);
        await store.DisableSourceAsync(old.SourceId);
        var reconcile = new ReconcileSource(scanner);
        Assert.Equal(SourceReconciliationDisposition.NotAuthorized,
            (await reconcile.ExecuteAsync(store, store.Id, old)).Disposition);
        File.WriteAllText(path, "newmarker");
        store = await WorkspaceStore.OpenAsync(data, id);
        var second = await Import(SourceFormats.MarkdownAndText);
        Assert.Equal(old.SourceId, second.SourceId);
        store = await WorkspaceStore.OpenAsync(data, id);
        var current = Assert.Single(await store.ReadEnabledGrantsForTestAsync());
        Assert.True(current.Generation > old.Generation);
        Assert.Equal(SourceFormats.MarkdownAndText, current.Formats);
        var browse = new BrowseSourceDocuments(scanner);
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, (await browse.ListAsync(store, store.Id, old, [old])).Disposition);
        Assert.Equal(SourceReconciliationDisposition.NotAuthorized,
            (await reconcile.ExecuteAsync(store, store.Id, old)).Disposition);
        var listing = await browse.ListAsync(store, store.Id, current, [current]);
        Assert.Equal(2, listing.Candidates.Count);
        var candidate = Assert.Single(listing.Candidates, c => c.RelativePath == "other.txt");
        Assert.Equal("txtmarker", (await browse.OpenAsync(store, store.Id, current, [current], candidate)).Document?.Content);
        var rebuilt = await reconcile.ExecuteAsync(store, store.Id, current);
        Assert.Equal(SourceReconciliationDisposition.Indexed, rebuilt.Disposition);
        Task Publish(MarkdownScanResult result) =>
            ((ISourceIndexer)store).IndexCompleteSourceAsync(store.Id, old.SourceId, result, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(scan));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(scan with { Grant = null }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(scan with { Grant = current, WorkspaceId = "foreign" }));
        foreach (var invalid in new[] { "../other.txt", "credentials.txt" })
            await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(scan with
            { Grant = current, Documents = [new(invalid, "injected")] }));
        Task<IReadOnlyList<MaiksB.Studio.Core.Search.SearchHit>> Search(string query) =>
            store.SearchAsync(store.Id, query, 5, [old.SourceId], default);
        Assert.Empty(await Search("oldmarker"));
        Assert.Single(await Search("newmarker"));
        var hit = Assert.Single(await Search("txtmarker"));
        var open = new OpenSearchHit(scanner);
        Assert.Equal(OpenSearchHitDisposition.Opened,
            (await open.ExecuteAsync(store, store.Id, hit, [current])).Disposition);
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized,
            (await open.ExecuteAsync(store, store.Id, hit, [old])).Disposition);
        await store.DisableSourceAsync(old.SourceId);
        await Import(SourceFormats.Markdown);
        store = await WorkspaceStore.OpenAsync(data, id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(rebuilt.Scan!));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(scan));
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized,
            (await open.ExecuteAsync(store, store.Id, hit, [current])).Disposition);
        Assert.Empty(await Search("txtmarker"));
        Assert.Single(await Search("newmarker"));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreKeepsBothSnapshotVersionsPassiveAndMigrationRollsBack(bool legacy)
    {
        using var fixture = new TestDirectory();
        var data = Path.Combine(fixture.Path, "live");
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        File.WriteAllText(Path.Combine(root, "a.txt"), "marker");
        var id = WorkspaceId.Create();
        var store = await WorkspaceStore.OpenAsync(data, id);
        var imported = await new ImportMarkdownSource(new MarkdownSourceScanner()).ExecuteAsync(store.Id, data, root,
            store, store, formats: legacy ? SourceFormats.Markdown : SourceFormats.MarkdownAndText);
        var snapshot = Path.Combine(fixture.Path, "snapshot.sqlite");
        var saved = await new CreateWorkspaceSnapshot().ExecuteAsync(id, (IWorkspaceSnapshotStore)store, snapshot);
        Assert.Equal(WorkspaceSnapshotStatus.Created, saved.Status);
        if (legacy)
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={snapshot};Pooling=False");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE source_grants DROP COLUMN access_mode; ALTER TABLE source_grants DROP COLUMN generation;
                ALTER TABLE source_grants DROP COLUMN formats;
                PRAGMA user_version=8;
                """;
            cmd.ExecuteNonQuery();
            Assert.Throws<OperationCanceledException>(() => WorkspaceDatabaseFiles.Initialize(db, id,
                WorkspaceDatabaseFiles.DatabaseKind.Workspace, new CancellationToken(true)));
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(8L, cmd.ExecuteScalar());
            cmd.CommandText = "SELECT count(*) FROM pragma_table_info('source_grants');";
            Assert.Equal(3L, cmd.ExecuteScalar());
            var copy = Path.Combine(fixture.Path, "legacy", id.Value);
            Directory.CreateDirectory(copy);
            db.Close();
            File.Copy(snapshot, Path.Combine(copy, "workspace.sqlite"));
            var migrated = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "legacy"), id);
            var originalGrant = Assert.Single(await migrated.ReadEnabledGrantsForTestAsync());
            Assert.Equal(imported.Grant, originalGrant);
            Assert.Empty((await new ReconcileSource(new MarkdownSourceScanner()).ExecuteAsync(migrated,
                id.Value, originalGrant)).Documents);
        }
        var original = File.ReadAllBytes(snapshot);
        var target = Path.Combine(fixture.Path, "restored");
        var result = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshot, target);
        Assert.Equal(WorkspaceRestoreStatus.Restored, result.Status);
        Assert.Equal(original, File.ReadAllBytes(snapshot));
        var newId = Assert.IsType<WorkspaceId>(result.WorkspaceId);
        Assert.NotEqual(id, newId);
        var restored = (WorkspaceStore)await new WorkspaceStoreFactory().OpenAsync(target, newId, default);
        var grant = Assert.Single(await ((ISourceGrantStore)restored).GetSourceGrantsAsync(restored.Id, default));
        Assert.Equal(imported.SourceId, grant.SourceId);
        Assert.False(grant.IsEnabled);
        Assert.Equal(legacy ? SourceFormats.Markdown : SourceFormats.MarkdownAndText, grant.Formats);
        Assert.Empty(await restored.GetIndexedSourceIdsAsync(restored.Id));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task DefaultScannerKeepsExistingMarkdownOnlyScanAndBrowsePolicy()
    {
        using var source = new TestDirectory();
        var sourceRoot = Directory.CreateDirectory(Path.Combine(source.Path, "source")).FullName;
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.md"), "markdown");
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.txt"), "plain text");
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "credentials.txt"), "synthetic secret");

        var scanner = new MarkdownSourceScanner();
        var scan = await scanner.ScanAsync(sourceRoot);
        var list = await scanner.ListAsync(sourceRoot);

        Assert.Equal(ScanStatus.Complete, scan.Status);
        Assert.Equal("note.md", Assert.Single(scan.Documents).RelativePath);
        Assert.Equal(ScanStatus.Complete, list.Status);
        Assert.Equal("note.md", Assert.Single(list.Candidates).RelativePath);

        var workspace = await WorkspaceStore.OpenAsync(Path.Combine(source.Path, "workspace"), WorkspaceId.Create());
        var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, true);
        await ((ISourceGrantStore)workspace).GrantSourceAsync(workspace.Id, grant.SourceId, grant.Root, CancellationToken.None);
        var reconcile = new ReconcileSource(scanner);
        var indexed = await reconcile.ExecuteAsync(workspace, workspace.Id, grant);
        Assert.Equal(SourceReconciliationDisposition.Indexed, indexed.Disposition);
        Assert.Equal("note.md", Assert.Single(indexed.Documents).RelativePath);
        Assert.Single(await workspace.SearchAsync(workspace.Id, "markdown", 10, [grant.SourceId], CancellationToken.None));
        Assert.Empty(await workspace.SearchAsync(workspace.Id, "plain text", 10, [grant.SourceId], CancellationToken.None));

        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.txt"), "rebuilt txtmarker");
        var rebuilt = await reconcile.ExecuteAsync(workspace, workspace.Id, grant);
        Assert.Equal(SourceReconciliationDisposition.Indexed, rebuilt.Disposition);
        Assert.Empty(await workspace.SearchAsync(workspace.Id, "txtmarker", 10, [grant.SourceId], CancellationToken.None));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task InternalOptInScannerListsAndOpensLiteralTextThroughTheExistingBrowseGrantBoundary()
    {
        using var source = new TestDirectory();
        const string contents = "**literal syntax** <tag>\n[line](https://example.invalid)";
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.txt"), contents, new System.Text.UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(source.Path, "credentials.txt"), "synthetic secret");
        await File.WriteAllTextAsync(Path.Combine(source.Path, "page.html"), "not supported");

        var scanner = new MarkdownSourceScanner(null, SourceFormats.MarkdownAndText);
        var scan = await scanner.ScanAsync(source.Path);
        Assert.Equal(ScanStatus.Complete, scan.Status);
        Assert.Equal("note.txt", Assert.Single(scan.Documents).RelativePath);
        Assert.Equal(contents, scan.Documents[0].Content);

        var grant = new SourceGrant("source-a", source.Path, true, SourceFormats.MarkdownAndText);
        var session = new SyntheticGrantReader("workspace-a", grant);
        var browse = new BrowseSourceDocuments(scanner);
        var denied = await browse.ListAsync(session, session.WorkspaceId, grant, Array.Empty<SourceGrant>());
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, denied.Disposition);
        Assert.Empty(denied.Candidates);
        var listing = await browse.ListAsync(session, session.WorkspaceId, grant, [grant]);

        Assert.Equal(BrowseSourceDisposition.Complete, listing.Disposition);
        var candidate = Assert.Single(listing.Candidates);
        Assert.Equal("note.txt", candidate.RelativePath);
        var opened = await browse.OpenAsync(session, session.WorkspaceId, grant, [grant], candidate);
        Assert.Equal(BrowseSourceDisposition.Complete, opened.Disposition);
        Assert.Equal(contents, opened.Document?.Content);
        Assert.Equal("note.txt", opened.OpenedDocumentIdentity?.RelativePath);
        var expectedRevision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(contents))).ToLowerInvariant();
        Assert.Equal(expectedRevision, opened.OpenedDocumentIdentity?.Revision);

        var forged = await browse.OpenAsync(session, session.WorkspaceId, grant, [grant],
            new MarkdownDocumentCandidate("../outside.txt", candidate.Length));
        Assert.Equal(BrowseSourceDisposition.Unavailable, forged.Disposition);
        Assert.Null(forged.Document);
        var cancelled = await browse.OpenAsync(session, session.WorkspaceId, grant, [grant], candidate,
            new CancellationToken(canceled: true));
        Assert.Equal(BrowseSourceDisposition.Cancelled, cancelled.Disposition);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task InternalOptInScannerRetainsStrictUtf8AndExistingSizeLimits()
    {
        using var source = new TestDirectory();
        var invalidRoot = Directory.CreateDirectory(Path.Combine(source.Path, "invalid")).FullName;
        var largeRoot = Directory.CreateDirectory(Path.Combine(source.Path, "large")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(invalidRoot, "invalid.txt"), [0xff, 0xfe]);
        await File.WriteAllBytesAsync(Path.Combine(largeRoot, "large.txt"), [1, 2, 3, 4, 5, 6]);
        var scanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 5),
            SourceFormats.MarkdownAndText);

        var listing = await scanner.ListAsync(largeRoot);
        var oversizedScan = await scanner.ScanAsync(largeRoot);
        var invalidCandidate = new MarkdownDocumentCandidate("invalid.txt", 2);
        var invalidScan = await scanner.ScanAsync(invalidRoot);

        Assert.Equal(ScanStatus.Incomplete, listing.Status);
        Assert.Equal("file-size-limit", listing.ErrorCode);
        Assert.Equal(ScanStatus.Incomplete, oversizedScan.Status);
        Assert.Empty(oversizedScan.Documents);
        Assert.Equal(ScanStatus.Failed, invalidScan.Status);
        Assert.Null(await scanner.OpenAsync(invalidRoot, invalidCandidate));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData("literal.txt")]
    [InlineData("literal.TXT")]
    public async Task LiteralTextIsNotAnOutgoingGraphLink(string fileName)
    {
        using var fixture = new TestDirectory();
        var source = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(fixture.Path, "data")).FullName;
        File.WriteAllText(Path.Combine(source, "target.md"), "targetmarker");
        File.WriteAllText(Path.Combine(source, fileName), "[not a Markdown link](target.md)");
        File.WriteAllText(Path.Combine(source, "origin.md"), "[actual link](target.md)");
        var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
        var scanner = new MarkdownSourceScanner();
        var imported = await new ImportMarkdownSource(scanner).ExecuteAsync(store.Id, data, source, store, store,
            formats: SourceFormats.MarkdownAndText);
        var grant = Assert.IsType<SourceGrant>(imported.Grant);
        var hit = Assert.Single(await store.SearchAsync(store.Id, "targetmarker", 10, [grant.SourceId], default));
        var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, store.Id, hit, [grant]);
        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        var scan = Assert.IsType<MarkdownScanResult>(opened.Scan);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        var active = Assert.IsType<SourceGrant>(opened.Grant);
        Assert.Equal("origin.md", Assert.Single(MarkdownBacklinkFinder.Find(scan, store.Id, active, identity)).RelativePath);
        var graph = MarkdownExplicitLinkGraphFinder.Find(scan, store.Id, active, identity);
        Assert.Contains(graph.Edges, e => e.FromPath == "origin.md" && e.ToPath == "target.md");
        Assert.DoesNotContain(graph.Edges, e => e.FromPath == fileName);
    }

    private sealed class SyntheticGrantReader(string workspaceId, SourceGrant grant) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId { get; } = workspaceId;

        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string requestedWorkspaceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<SourceGrant> grants = requestedWorkspaceId == WorkspaceId ? [grant] : Array.Empty<SourceGrant>();
            return Task.FromResult(grants);
        }
    }

    private sealed class TestDirectory : IDisposable
    {
        public string Path { get; }
        public TestDirectory()
        {
            var createdPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(createdPath);
            var fullPath = System.IO.Path.GetFullPath(createdPath);
            var current = System.IO.Path.GetPathRoot(fullPath)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, fullPath)
                         .Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    current = target.FullName;
            }
            Path = current;
        }
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
    }
}
