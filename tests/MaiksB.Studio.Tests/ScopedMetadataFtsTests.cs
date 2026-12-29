using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Mcp;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace MaiksB.Studio.Tests;

public sealed class ScopedMetadataFtsTests
{
    [Fact, Trait("Suite", "Integration")]
    public async Task ExcludedCorpusCannotReorderAllowedMetadataHits()
    {
        var root = EditorTestPaths.CreateDirectory("scope-rank-").FullName;
        try
        {
            var data = Path.Combine(root, "data"); var allow = Path.Combine(root, "allow"); var exclude = Path.Combine(root, "exclude");
            foreach (var dir in new[] { data, allow, exclude }) Directory.CreateDirectory(dir);
            const string textA = "alpha alpha alpha beta"; const string textB = "alpha beta beta beta";
            await File.WriteAllTextAsync(Path.Combine(allow, "a.md"), textA);
            await File.WriteAllTextAsync(Path.Combine(allow, "b.md"), textB);
            var store = await WorkspaceStore.OpenAsync(data, WorkspaceId.Create());
            var allowedId = Guid.NewGuid().ToString("N"); var excludedId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(allowedId, allow); await store.GrantSourceAsync(excludedId, exclude);
            await Index(store, allowedId, allow);
            var scoped = store.CreateScopedMetadataIndex();
            var tool = new SearchDocumentsTool(new SearchDocuments(), scoped, store.Id, [allowedId]);
            string? firstJson = null;
            foreach (var (token, sharedFirst) in new[] { ("alpha", "b.md"), ("beta", "a.md"), ("alpha", "b.md") })
            {
                for (var i = 0; i < 8; i++) await File.WriteAllTextAsync(Path.Combine(exclude, $"hidden-{i}.md"), $"{token} filler filler filler");
                await Index(store, excludedId, exclude);
                var shared = Assert.Single(await store.SearchAsync(store.Id, "alpha beta", 1, [allowedId], default));
                Assert.Equal(sharedFirst, shared.RelativePath); // real negative control
                var result = await tool.SearchDocumentsAsync("alpha beta", 1);
                Assert.False(result.IsError is true);
                var json = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
                using var document = JsonDocument.Parse(json);
                var entry = Assert.Single(document.RootElement.EnumerateArray());
                Assert.Equal("a.md", entry.GetProperty("relativePath").GetString());
                Assert.Equal(DocumentRevision.Compute(textA), entry.GetProperty("revision").GetString());
                Assert.Equal(new[] { "relativePath", "revision" }, entry.EnumerateObject().Select(x => x.Name).Order().ToArray());
                Assert.Equal(firstJson ?? json, json); firstJson = json;
            }
            Assert.Empty(await scoped.SearchAsync(store.Id, "alpha beta", 1, [], default));
            await Assert.ThrowsAsync<SearchWorkspaceMismatchException>(() => scoped.SearchAsync(WorkspaceId.Create().Value, "alpha beta", 1, [allowedId], default));
            Assert.Equal(textA, await File.ReadAllTextAsync(Path.Combine(allow, "a.md")));
            Assert.Equal(textB, await File.ReadAllTextAsync(Path.Combine(allow, "b.md")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData(true)] [InlineData(false)]
    public async Task ScopeChangeRejectsEntireRankingEvenWhenChangedSourceDoesNotMatch(bool insideStore)
    {
        var root = EditorTestPaths.CreateDirectory("scope-race-").FullName;
        try
        {
            var data = Path.Combine(root,"data"); var a = Path.Combine(root,"a"); var b = Path.Combine(root,"b");
            foreach (var dir in new[] { data, a, b }) Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(Path.Combine(a,"a.md"),"alpha beta");
            await File.WriteAllTextAsync(Path.Combine(b,"b.md"),"filler only");
            var store = await WorkspaceStore.OpenAsync(data,WorkspaceId.Create());
            var x=Guid.NewGuid().ToString("N"); var y=Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(x,a); await store.GrantSourceAsync(y,b);
            await Index(store,x,a); await Index(store,y,b);
            var scoped = store.CreateScopedMetadataIndex();
            async Task Revoke(CancellationToken token) { await store.DisableSourceAsync(y,token); }
            if (insideStore) store.SearchQueryCompletedOverride = async token => { store.SearchQueryCompletedOverride=null; await Revoke(token); };
            var tool = new SearchDocumentsTool(new SearchDocuments(), insideStore ? scoped : new Boundary(scoped,Revoke), store.Id,[x,y]);
            var result = await tool.SearchDocumentsAsync("alpha beta",1);
            Assert.True(result.IsError is true);
            Assert.DoesNotContain("a.md",Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
            var next = await new SearchDocumentsTool(new SearchDocuments(),scoped,store.Id,[x,y]).SearchDocumentsAsync("alpha beta",1);
            Assert.False(next.IsError is true);
            Assert.Contains("a.md",Assert.IsType<TextContentBlock>(Assert.Single(next.Content)).Text);
        }
        finally { Directory.Delete(root,true); }
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData("rows")] [InlineData("bytes")] [InlineData("cancellation")]
    public void BudgetOrCancellationNeverProducesPartialResult(string mode)
    {
        var root = EditorTestPaths.CreateDirectory("scoped-budget-").FullName;
        try
        {
            var db = new FixtureDatabase(Path.Combine(root,"fixture.sqlite"));
            using (var c=db.Open())
            {
                using var setup=c.CreateCommand(); setup.CommandText="CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED,relative_path UNINDEXED,revision UNINDEXED,content,tokenize='unicode61');"; setup.ExecuteNonQuery();
                using var tx=c.BeginTransaction(); using var add=c.CreateCommand(); add.Transaction=tx;
                add.CommandText="INSERT INTO search_fts VALUES ('allow',$path,'r',$text);";
                add.Parameters.AddWithValue("$path","match.md"); add.Parameters.AddWithValue("$text","alpha beta"); add.ExecuteNonQuery();
                if(mode=="rows")
                {
                    add.Parameters["$text"].Value="nonmatching";
                    for(var i=0;i<ScopedMetadataFts.MaximumRows;i++) { add.Parameters["$path"].Value=$"other-{i}.md"; add.ExecuteNonQuery(); }
                }
                if(mode=="bytes")
                {
                    add.Parameters["$path"].Value="large.md";
                    add.Parameters["$text"].Value=new string('x',checked((int)ScopedMetadataFts.MaximumUtf8Bytes)); add.ExecuteNonQuery();
                }
                tx.Commit();
            }
            var query=new ScopedMetadataFts(db);
            if(mode=="cancellation") Assert.Throws<OperationCanceledException>(()=>query.Search("workspace","\"alpha\" AND \"beta\"",1,["allow"],new CancellationToken(true)));
            else Assert.Throws<SearchScopeUnavailableException>(()=>query.Search("workspace","\"alpha\" AND \"beta\"",1,["allow"],default));
        }
        finally { Directory.Delete(root,true); }
    }

    [Fact, Trait("Suite", "Integration")]
    public void ExcludedOversizedCorpusDoesNotSpendAllowedBudgetOrAlterSourceTable()
    {
        var root = EditorTestPaths.CreateDirectory("scope-budget-exclusion-").FullName;
        try
        {
            var db = new FixtureDatabase(Path.Combine(root, "fixture.sqlite"));
            using (var c = db.Open())
            {
                using var setup = c.CreateCommand();
                setup.CommandText = "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED,relative_path UNINDEXED,revision UNINDEXED,content,tokenize='unicode61'); INSERT INTO search_fts VALUES ('allow','match.md','r','alpha beta');";
                setup.ExecuteNonQuery();
                using var excluded = c.CreateCommand();
                excluded.CommandText = "INSERT INTO search_fts VALUES ('exclude','hidden.md','x',$large);";
                excluded.Parameters.AddWithValue("$large", new string('x', checked((int)ScopedMetadataFts.MaximumUtf8Bytes + 1)));
                excluded.ExecuteNonQuery();
            }
            var query = new ScopedMetadataFts(db);
            for (var i = 0; i < 2; i++)
            {
                var hit = Assert.Single(query.Search("workspace", "\"alpha\" AND \"beta\"", 1, ["allow"], default));
                Assert.Equal("match.md", hit.RelativePath); Assert.Equal("r", hit.Revision); Assert.Empty(hit.Snippet);
            }
            using var confirm = db.Open(); using var count = confirm.CreateCommand();
            count.CommandText = "SELECT count(*) FROM search_fts;";
            Assert.Equal(2L, (long)count.ExecuteScalar()!);
            count.CommandText = "SELECT count(*) FROM sqlite_master WHERE name LIKE 'scoped%';";
            Assert.Equal(0L, (long)count.ExecuteScalar()!);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task Index(WorkspaceStore store,string id,string root)
    {
        var scan=await new MarkdownSourceScanner().ScanAsync(root);
        Assert.Equal(ScanStatus.Complete,scan.Status);
        await store.IndexCompleteSourceAsync(id,scan);
    }

    private sealed class FixtureDatabase(string path) : IIndexDatabaseOpener
    {
        public SqliteConnection Open() { var c=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path,Pooling=false }.ToString()); c.Open(); return c; }
    }
    private sealed class Boundary(IScopeIsolatedSearchIndex inner, Func<CancellationToken,Task> after) : IScopeIsolatedSearchIndex
    {
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId,CancellationToken token)=>inner.GetEnabledSourceIdsAsync(workspaceId,token);
        public Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId,CancellationToken token)=>inner.GetEnabledSearchGrantsAsync(workspaceId,token);
        public async Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId,string query,int limit,IReadOnlyCollection<string> scope,CancellationToken token)
        {
            var hits=await inner.SearchAsync(workspaceId,query,limit,scope,token); await after(token); return hits;
        }
    }
}
