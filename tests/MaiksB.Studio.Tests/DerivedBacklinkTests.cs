using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class DerivedBacklinkTests
{
    [Fact, Trait("Suite", "Integration")]
    public async Task DesktopImportReopenRebuildAndRegrantKeepWorkspaceEvidenceSeparate()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            using var services = DesktopServices.CreateProvider();
            var import = services.GetRequiredService<ImportMarkdownSource>();
            var reconcile = services.GetRequiredService<ReconcileSource>();
            var open = services.GetRequiredService<OpenSearchHit>();
            // macOS may expose its temporary directory through /var. Give the real scanner
            // a physical fixture path without relaxing its production symlink checks.
            var physical = temp.Root;
            foreach (var part in Path.GetRelativePath(physical.FullName, temp.FullName).Split(Path.DirectorySeparatorChar))
            {
                var next = new DirectoryInfo(Path.Combine(physical.FullName, part));
                physical = next.ResolveLinkTarget(returnFinalTarget: true) as DirectoryInfo ?? next;
            }
            var data = Path.Combine(physical.FullName, "stores");
            var id = WorkspaceId.Create();
            var a = await WorkspaceStore.OpenAsync(data, id);
            var b = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var root = physical.CreateSubdirectory("source").FullName;
            var origin = Path.Combine(root, "origin.md");
            File.WriteAllText(origin, "[link](target.md) [again](target.md)");
            File.WriteAllText(Path.Combine(root, "target.md"), "target");
            File.WriteAllText(Path.Combine(root, "other.md"), "![img](target.md) `[code](target.md)`");
            var grant = Assert.IsType<SourceGrant>((await import.ExecuteAsync(a.Id, data, root, a, a)).Grant);
            await b.GrantSourceAsync(grant.SourceId, root);
            Assert.Equal(grant, Assert.Single(await b.ReadEnabledGrantsForTestAsync()));

            Task<OpenSearchHitResult> Open(WorkspaceStore store) => open.ExecuteAsync(store, store.Id,
                new SearchHit(store.Id, grant.SourceId, "target.md", DocumentRevision.Compute("target"), ""), [grant]);
            Task<IReadOnlyList<IndexedOrigin>?> Read(WorkspaceStore store, OpenSearchHitResult opened) =>
                ((IBacklinkIndex)store).ReadOriginsAsync(grant, opened.Scan!, opened.OpenedDocumentIdentity!, default);
            var first = await Open(a);
            var second = await Open(b);
            a = await WorkspaceStore.OpenAsync(data, id);
            Assert.Equal("origin.md", Assert.Single((await Read(a, first))!).RelativePath);
            Assert.Null(await Read(b, first));
            Assert.Null(await Read(b, second));
            var indexed = (await reconcile.ExecuteAsync(b, b.Id, grant)).Scan!;
            Assert.Single((await Read(b, second))!);
            var key = DerivedBacklinks.Prefix + grant.SourceId;
            await Assert.ThrowsAsync<ArgumentException>(() => a.GetIndexEntryAsync(key));
            await Assert.ThrowsAsync<ArgumentException>(() => a.SetIndexEntryAsync(key, "invalid"));
            var original = Payload(a, key);
            Payload(a, key, Payload(b, key));
            Assert.Null(await Read(a, first));
            Payload(a, key, original.Replace("[0]", "[1]", StringComparison.Ordinal));
            Assert.Null(await Read(a, first));
            Payload(a, key, original);
            Assert.Single((await Read(a, first))!);
            Task Publish(MarkdownScanResult scan) =>
                ((ISourceIndexer)a).IndexCompleteSourceAsync(a.Id, grant.SourceId, scan, default);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(indexed));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(indexed with
                { WorkspaceId = a.Id, Status = ScanStatus.Incomplete }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(indexed with { WorkspaceId = a.Id }));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ((ISourceIndexer)b).IndexCompleteSourceAsync(b.Id, grant.SourceId, indexed, default));
            var raw = new MarkdownScanResult(ScanStatus.Complete, indexed.Documents, SourcePath: root)
                { WorkspaceId = a.Id, Grant = grant };
            Assert.Single((await Read(a, first))!);
            await a.RebuildIndexAsync();
            Assert.Null(await Read(a, first));
            await Publish(raw);
            Assert.Null(await Read(a, first));
            await reconcile.ExecuteAsync(a, a.Id, grant);
            Assert.Single((await Read(a, first))!);
            File.WriteAllText(origin, "no links");
            File.WriteAllText(Path.Combine(root, "other.md"), "[new](target.md)");
            var changed = await Open(a);
            Assert.Null(await Read(a, changed));
            await reconcile.ExecuteAsync(a, a.Id, grant);
            Assert.Null(await Read(a, first));
            Assert.Equal(new IndexedOrigin("other.md", DocumentRevision.Compute("[new](target.md)")),
                Assert.Single((await Read(a, changed))!));
            Assert.Null(await Read(b, await Open(b)));
            await a.DisableSourceAsync(grant.SourceId);
            Assert.Null(await Read(a, changed));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(raw));
            await a.GrantSourceAsync(grant.SourceId, root);
            var current = Assert.Single(await a.ReadEnabledGrantsForTestAsync());
            Assert.True(current.Generation > grant.Generation);
            await reconcile.ExecuteAsync(a, a.Id, current);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Publish(raw));
            Assert.Null(await Read(a, changed));
            var reopened = await open.ExecuteAsync(a, a.Id,
                new SearchHit(a.Id, current.SourceId, "target.md", DocumentRevision.Compute("target"), ""), [current]);
            Assert.Single((await ((IBacklinkIndex)a).ReadOriginsAsync(current, reopened.Scan!,
                reopened.OpenedDocumentIdentity!, default))!);
            ((IWorkspaceIndexWriteRetirement)a).RetireIndexWrites();
            Assert.Null(await ((IBacklinkIndex)a).ReadOriginsAsync(current, reopened.Scan!,
                reopened.OpenedDocumentIdentity!, default));
            Assert.Equal("origin.md", Assert.Single((await Read(b, second))!).RelativePath);
        }
        finally { temp.Delete(true); }
    }

    private static string Payload(WorkspaceStore store, string key, string? replacement = null)
    {
        var path = Path.Combine(Path.GetDirectoryName(store.WorkspaceFilePath)!, "index.sqlite");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$key", key);
        if (replacement != null)
        {
            command.CommandText = "UPDATE index_entries SET value=$value WHERE key=$key;";
            command.Parameters.AddWithValue("$value", replacement);
            Assert.Equal(1, command.ExecuteNonQuery());
        }
        command.CommandText = "SELECT value FROM index_entries WHERE key=$key;";
        return Assert.IsType<string>(command.ExecuteScalar());
    }
}
