using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Mcp;
using MaiksB.Studio.Persistence;
using ModelContextProtocol.Protocol;

namespace MaiksB.Studio.Tests;

// Real Store/Core/tool regression with controlled synthetic interleaving; no real client connection.
public sealed class McpGrantGenerationTests
{
    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("stable", true)]
    [InlineData("revoked-after", false)]
    [InlineData("regrant-inside-store", false)]
    [InlineData("regrant-after-store", false)]
    [InlineData("regrant-after-store-reindexed", false)]
    [InlineData("regrant-before-store", false)]
    public async Task RequestCannotPublishHitFromPreviousGrant(string mode, bool expectOldHit)
    {
        var root = EditorTestPaths.CreateDirectory("mcp-generation-").FullName;
        var data = Path.Combine(root, "data");
        var source = Path.Combine(root, "source");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(source);
        try
        {
            var oldPath = Path.Combine(source, "old.md");
            await File.WriteAllTextAsync(oldPath, "synthetic alpha generation sentinel");
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(data, workspace);
            var id = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(id, source);
            var first = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
            var scan = await new MarkdownSourceScanner().ScanAsync(source);
            Assert.Equal(ScanStatus.Complete, scan.Status);
            await store.IndexCompleteSourceAsync(id, scan);
            var old = Assert.Single(await store.SearchAsync(workspace.Value, "generation sentinel", 10, [id], default));
            async Task Change(CancellationToken token)
            {
                await store.DisableSourceAsync(id, token);
                if (mode == "revoked-after") return;
                await store.GrantSourceAsync(id, source, token);
                var next = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));
                Assert.NotEqual(first.Generation, next.Generation);
                // Regrant clears the derived index; no old result can be found in a fresh query.
                Assert.Empty(await store.SearchAsync(workspace.Value, "generation sentinel", 10, [id], token));
                if (mode is "regrant-after-store-reindexed" or "regrant-before-store")
                {
                    File.Delete(oldPath);
                    await File.WriteAllTextAsync(Path.Combine(source, "new.md"), "synthetic beta generation sentinel", token);
                    var reconciliation = await new ReconcileSource(new MarkdownSourceScanner())
                        .ExecuteAsync(store, workspace.Value, next, token);
                    Assert.Equal(SourceReconciliationDisposition.Indexed, reconciliation.Disposition);
                }
            }
            if (mode == "regrant-inside-store")
                store.SearchQueryCompletedOverride = async token =>
                {
                    store.SearchQueryCompletedOverride = null;
                    await Change(token);
                };
            var wrapper = new Boundary(store,
                mode == "regrant-before-store" ? Change : null,
                mode is "regrant-after-store" or "revoked-after" or "regrant-after-store-reindexed" ? Change : null);
            var result = await new SearchDocumentsTool(new SearchDocuments(), wrapper, workspace.Value, [id])
                .SearchDocumentsAsync("generation sentinel", 10);
            Assert.False(result.IsError is true);
            var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
            if (expectOldHit)
            {
                Assert.Contains("old.md", text, StringComparison.Ordinal);
                Assert.Contains(old.Revision, text, StringComparison.Ordinal);
            }
            else Assert.Equal("[]", text);
            Assert.Equal(2, wrapper.GrantReads);
            if (mode is "regrant-after-store-reindexed" or "regrant-before-store")
            {
                var fresh = await new SearchDocumentsTool(new SearchDocuments(), new Boundary(store, null, null),
                    workspace.Value, [id]).SearchDocumentsAsync("generation sentinel", 10);
                Assert.False(fresh.IsError is true);
                var freshText = Assert.IsType<TextContentBlock>(Assert.Single(fresh.Content)).Text;
                Assert.Contains("new.md", freshText, StringComparison.Ordinal);
                Assert.DoesNotContain(old.Revision, freshText, StringComparison.Ordinal);
            }
            else if (mode != "stable")
                Assert.Empty(await store.SearchAsync(workspace.Value, "generation sentinel", 10, [id], default));
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Boundary(WorkspaceStore store,
        Func<CancellationToken, Task>? beforeStore, Func<CancellationToken, Task>? afterStore) : ISearchIndex
    {
        public int GrantReads { get; private set; }

        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken token) =>
            store.GetEnabledSourceIdsAsync(workspaceId, token);

        public Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(
            string workspaceId, CancellationToken token)
        {
            GrantReads++;
            return store.GetEnabledSearchGrantsAsync(workspaceId, token);
        }

        public async Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> scope, CancellationToken token)
        {
            if (beforeStore is not null) await beforeStore(token);
            var hits = await store.SearchAsync(workspaceId, query, limit, scope, token);
            if (afterStore is not null) await afterStore(token);
            return hits;
        }
    }
}
