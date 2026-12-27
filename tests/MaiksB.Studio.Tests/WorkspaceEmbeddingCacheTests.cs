using System.Diagnostics;
using Xunit.Abstractions;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

[Trait("Suite", "Integration")]
public sealed class WorkspaceEmbeddingCacheTests(ITestOutputHelper output)
{
    [Fact]
    public async Task ReopensExactProfileAndKeepsIndexSeparateFromAuthoritativeValues()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
        Assert.Equal(1, f.CountCache());
        Assert.Equal(0, f.CountAuthoritativeCache());
        Assert.Equal("keep", await f.Store.GetAsync("user-note"));
        await f.Reopen();
        var result = await f.Embed();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, result.Disposition);
        Assert.Equal(new float[] { 1, 2 }, Assert.Single(result.Segments).Vector);
        Assert.Equal(1, f.Provider.Calls);
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed("model-rev-b")).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        Assert.Equal(2, f.CountCache());
        await Assert.ThrowsAsync<ArgumentException>(() => f.Store.GetIndexEntryAsync("embedding.v1:guess"));
        await Assert.ThrowsAsync<ArgumentException>(() => f.Store.SetIndexEntryAsync("embedding.v1:guess", "invalid"));
        await f.Store.RebuildIndexAsync();
        Assert.Equal(0, f.CountCache());
        Assert.Equal("keep", await f.Store.GetAsync("user-note"));
    }

    [Fact]
    public async Task ChangedSourceIsStaleUntilReindexAndOldCacheIsRemoved()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        await File.WriteAllTextAsync(f.File, "synthetic alpha new revision");
        Assert.Equal(EmbedSelectedSearchHitDisposition.Stale, (await f.Embed()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
        await f.Index();
        Assert.Equal(0, f.CountCache());
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task ConfirmedUnchangedOrUnrelatedRevisionPreservesExactCacheWithoutProviderRecall()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
        await f.Index();
        Assert.Equal(1, f.CountCache());
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
        var unrelated = Path.Combine(f.Grant.Root, "unrelated.md");
        await File.WriteAllTextAsync(unrelated, "synthetic unrelated document");
        await f.Index();
        Assert.Equal(1, f.CountCache());
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
        Assert.Single(await f.Store.SearchAsync(f.Store.Id, "unrelated", 10, [f.Grant.SourceId], default));
        File.Delete(unrelated);
        await f.Index();
        Assert.Equal(1, f.CountCache());
    }

    [Fact]
    public async Task ReconcileEvictsChangedDocumentButKeepsExactOtherCachedDocument()
    {
        await using var f = await Fixture.Create();
        var beta = Path.Combine(f.Grant.Root, "beta.md");
        await File.WriteAllTextAsync(beta, "synthetic beta old");
        await f.Index();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var betaHit = Assert.Single(await f.Store.SearchAsync(f.Store.Id, "beta", 10, [f.Grant.SourceId], default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(betaHit)).Disposition);
        Assert.Equal(2, f.CountCache());
        Assert.Equal(2, f.Provider.Calls);

        await File.WriteAllTextAsync(beta, "synthetic beta new");
        await f.Index();
        Assert.Equal(1, f.CountCache());
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        Assert.Equal(EmbedSelectedSearchHitDisposition.Stale, (await f.EmbedHit(betaHit)).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        var changed = Assert.Single(await f.Store.SearchAsync(f.Store.Id, "beta", 10, [f.Grant.SourceId], default));
        Assert.NotEqual(betaHit.Revision, changed.Revision);
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(changed)).Disposition);
        Assert.Equal(3, f.Provider.Calls);
        Assert.Equal(2, f.CountCache());
    }

    [Fact]
    public async Task ExternalFolderMoveAndTargetDeletionReconcileExactPathsWithoutRebindingReferences()
    {
        await using var f = await Fixture.Create();
        var originalDirectory = Directory.CreateDirectory(Path.Combine(f.Grant.Root, "notes"));
        var movedDirectory = Path.Combine(f.Grant.Root, "archive");
        // FTS/scan paths are native; opened identities, backlink paths and Graph edges are slash-canonical.
        var oldNativePath = Path.Combine("notes", "target.md");
        var movedNativePath = Path.Combine("archive", "target.md");
        const string targetText = "synthetic targetmarker";
        const string innerLink = "[internal](target.md)";
        const string outsideLink = "[outside](notes/target.md)";
        await File.WriteAllTextAsync(Path.Combine(originalDirectory.FullName, "target.md"), targetText);
        await File.WriteAllTextAsync(Path.Combine(originalDirectory.FullName, "origin.md"), innerLink);
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "outside.md"), outsideLink);

        // Match the production scanner registration; a scanner without the resolver intentionally cannot persist backlinks.
        var scanner = new MarkdownSourceScanner(resolver: new ExplicitLinkResolver());
        var opener = new OpenSearchHit(scanner);
        var bookmarkOpener = new OpenBookmark(new BrowseSourceDocuments(scanner));
        var reconciliation = new ReconcileSource(scanner);
        await using var reconciler = new MarkdownSourceReconciler(f.Store, f.Grant, reconciliation);
        reconciler.Activate();
        // Wait for a complete real reconciliation after each external filesystem change.
        // An explicit catch-up hint makes this deterministic on all CI runners; it is not a native event-delivery assertion.
        async Task CatchUpAsync(Func<MarkdownScanResult, bool> predicate)
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Observed(BackgroundReconciliationNotice notice)
            {
                if (notice.Result is { Disposition: SourceReconciliationDisposition.Indexed, Scan: { } scan } &&
                    predicate(scan)) completed.TrySetResult();
            }
            reconciler.BackgroundReconciled += Observed;
            try
            {
                Assert.NotNull(reconciler.RequestCatchUp());
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally { reconciler.BackgroundReconciled -= Observed; }
        }

        Task<IReadOnlyList<SearchHit>> Search(string query) =>
            f.Store.SearchAsync(f.Store.Id, query, 10, [f.Grant.SourceId], default);
        Task<OpenSearchHitResult> Open(SearchHit hit) => opener.ExecuteAsync(f.Store, f.Store.Id, hit, [f.Grant]);
        Task<IReadOnlyList<IndexedOrigin>?> ReadOrigins(OpenSearchHitResult opened) =>
            ((IBacklinkIndex)f.Store).ReadOriginsAsync(f.Grant, opened.Scan!, opened.OpenedDocumentIdentity!, default);

        await CatchUpAsync(scan => scan.Documents.Any(x => x.RelativePath == oldNativePath));
        var before = Assert.Single(await Search("targetmarker"));
        Assert.Equal(oldNativePath, before.RelativePath);
        var opened = await Open(before);
        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        Assert.Equal("notes/target.md", opened.OpenedDocumentIdentity!.RelativePath);
        Assert.Equal(["notes/origin.md", "outside.md"], (await ReadOrigins(opened))!.Select(x => x.RelativePath));
        var graph = MarkdownExplicitLinkGraphFinder.Find(opened.Scan!, f.Store.Id, f.Grant, opened.OpenedDocumentIdentity!);
        Assert.True(graph.IsComplete);
        Assert.Equal(2, graph.Edges.Count);

        Assert.True(BookmarkReference.TryCapture(opened.OpenedDocumentIdentity, out var saved));
        Assert.Equal(BookmarkSaveStatus.Saved, await new BookmarkOperations().AddAsync(saved!.WorkspaceId, f.Store, saved));
        var notes = new NoteOperations();
        var note = (await notes.CreateAsync(saved.WorkspaceId, f.Store.Notes, "synthetic linked note")).Note!;
        var bound = await notes.SetSourceReferenceAsync(saved.WorkspaceId, f.Store.Notes, note, saved);
        Assert.Equal(NoteOperationStatus.Completed, bound.Status);
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(before)).Disposition);
        Assert.Equal(2, f.CountCache());
        Assert.Equal(2, f.Provider.Calls);

        Directory.Move(originalDirectory.FullName, movedDirectory);
        await CatchUpAsync(scan => scan.Documents.Any(x => x.RelativePath == movedNativePath) &&
            scan.Documents.All(x => x.RelativePath != oldNativePath));
        var after = Assert.Single(await Search("targetmarker"));
        Assert.Equal(movedNativePath, after.RelativePath);
        Assert.Equal(before.Revision, after.Revision); // same bytes, different document identity
        Assert.Equal(OpenSearchHitDisposition.Stale, (await Open(before)).Disposition);
        Assert.Equal(OpenBookmarkStatus.Missing, (await bookmarkOpener.ExecuteAsync(f.Store, f.Store.Id, saved, [f.Grant])).Status);
        Assert.Equal(saved, Assert.Single(await f.Store.ListBookmarksAsync(f.Store.Id)));
        Assert.Equal(saved, Assert.Single(await f.Store.Notes.ListNotesAsync()).SourceReference);
        Assert.Equal(1, f.CountCache());
        Assert.Equal("alpha.md", Assert.Single((await f.Rank()).Hits).Identity.RelativePath);
        Assert.Equal(2, f.Provider.Calls); // external changes never start a model request
        var openedMoved = await Open(after);
        Assert.Equal(OpenSearchHitDisposition.Opened, openedMoved.Disposition);
        Assert.Equal("archive/target.md", openedMoved.OpenedDocumentIdentity!.RelativePath);
        Assert.Equal("archive/origin.md", Assert.Single((await ReadOrigins(openedMoved))!).RelativePath);
        Assert.Null(await ReadOrigins(opened));
        var movedGraph = MarkdownExplicitLinkGraphFinder.Find(openedMoved.Scan!, f.Store.Id, f.Grant, openedMoved.OpenedDocumentIdentity!);
        Assert.True(movedGraph.IsComplete);
        Assert.Equal(new MarkdownGraphEdge("archive/origin.md", "archive/target.md", 1), Assert.Single(movedGraph.Edges));
        var rootOrigin = await Open(Assert.Single(await Search("outside")));
        var gap = MarkdownExplicitLinkGraphFinder.Find(rootOrigin.Scan!, f.Store.Id, f.Grant, rootOrigin.OpenedDocumentIdentity!);
        Assert.Equal("notes/target.md", Assert.Single(gap.GapCandidates).TargetPath);
        Assert.Empty(gap.Edges);

        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(after)).Disposition);
        Assert.Equal(3, f.Provider.Calls); // explicit new request is required for the new path
        Assert.Equal(2, f.CountCache());
        File.Delete(Path.Combine(movedDirectory, "target.md"));
        await CatchUpAsync(scan => scan.Documents.All(x => x.RelativePath != movedNativePath));
        Assert.Empty(await Search("targetmarker"));
        Assert.Equal(OpenSearchHitDisposition.Stale, (await Open(after)).Disposition);
        Assert.Null(await ReadOrigins(openedMoved));
        Assert.Equal(1, f.CountCache());
        Assert.Equal("alpha.md", Assert.Single((await f.Rank()).Hits).Identity.RelativePath);
        Assert.Equal(3, f.Provider.Calls);
        Assert.Equal(saved, Assert.Single(await f.Store.ListBookmarksAsync(f.Store.Id)));
        Assert.Equal(saved, Assert.Single(await f.Store.Notes.ListNotesAsync()).SourceReference);
        Assert.Equal("keep", await f.Store.GetAsync("user-note"));
    }

    [Fact]
    public async Task ConfirmedReconcileEvictsMalformedCacheEvenIfDocumentRevisionIsUnchanged()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        f.CorruptCache("{\"Key\":{},\"Key\":{},\"Segments\":[]}");
        await f.Index();
        Assert.Equal(0, f.CountCache());
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Theory]
    [InlineData("overlong")]
    [InlineData("nul")]
    [InlineData("blob")]
    public async Task ConfirmedReconcileBoundsMalformedCacheKeysBeforeMaterializingThem(string scenario)
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var prefix = DerivedEmbeddingCacheStore.Prefix + f.Grant.SourceId + ":";
        object key = scenario switch
        {
            "overlong" => prefix + new string('a', 100_000),
            "nul" => prefix + new string('a', 64) + "\0extra",
            _ => System.Text.Encoding.UTF8.GetBytes(prefix + new string('a', 64))
        };
        f.AddRawCacheKey(key);
        await f.Index();
        Assert.Equal(0, f.CountRawCacheEntries());
        Assert.Single(await f.Store.SearchAsync(f.Store.Id, "alpha", 10, [f.Grant.SourceId], default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Theory]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public async Task Utf16IndexPrunesRawAsciiBlobPrefixWithoutTouchingOtherSource(string encoding)
    {
        await using var f = await Fixture.Create();
        using var c = new SqliteConnection("Data Source=:memory:");
        c.Open();
        using (var setup = c.CreateCommand())
        {
            setup.CommandText = $"PRAGMA encoding='{encoding}'; CREATE TABLE index_entries(key TEXT PRIMARY KEY, value TEXT);";
            setup.ExecuteNonQuery();
            setup.CommandText = "PRAGMA encoding;";
            Assert.Equal(encoding, setup.ExecuteScalar());
        }
        byte[] sourceKey = System.Text.Encoding.ASCII.GetBytes(DerivedEmbeddingCacheStore.Prefix + f.Grant.SourceId + ":" + new string('a',64));
        byte[] otherKey = System.Text.Encoding.ASCII.GetBytes(DerivedEmbeddingCacheStore.Prefix + WorkspaceId.Create().Value + ":" + new string('a',64));
        using (var insert = c.CreateCommand())
        {
            insert.CommandText = "INSERT INTO index_entries(key,value) VALUES($own,'{}'),($other,'{}');";
            insert.Parameters.AddWithValue("$own", sourceKey);
            insert.Parameters.AddWithValue("$other", otherKey);
            Assert.Equal(2, insert.ExecuteNonQuery());
        }
        using (var tx = c.BeginTransaction(deferred: false))
        {
            DerivedEmbeddingCacheStore.PruneAfterReconciliation(c, tx, f.Store.Id, f.Grant, default);
            tx.Commit();
        }
        using var read = c.CreateCommand();
        read.CommandText = "SELECT key FROM index_entries;";
        using var rows = read.ExecuteReader();
        Assert.True(rows.Read());
        Assert.Equal(otherKey, (byte[])rows.GetValue(0));
        Assert.False(rows.Read());
    }

    [Fact]
    public async Task RevokeAndRegrantNeverReusesOldGenerationAndWrongWorkspaceCannotRead()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var key = f.Key();
        var old = f.Grant;
        var other = await WorkspaceStore.OpenAsync(f.Root, WorkspaceId.Create());
        Assert.Null(await ((IWorkspaceEmbeddingCacheStore)other).ReadEmbeddingAsync(key, old, default));
        await f.Store.DisableSourceAsync(old.SourceId);
        Assert.Null(await ((IWorkspaceEmbeddingCacheStore)f.Store).ReadEmbeddingAsync(key, old, default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.NotAuthorized, (await f.Embed()).Disposition);
        Assert.Equal(SourceIndexCleanupDisposition.Completed, await f.Store.CleanupRevokedSourceAsync(old.SourceId));
        Assert.Equal(0, f.CountCache());
        await f.Store.GrantSourceAsync(old.SourceId, old.Root);
        f.Grant = Assert.Single(await f.Store.ReadEnabledGrantsForTestAsync());
        Assert.NotEqual(old.Generation, f.Grant.Generation);
        await f.Index();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        Assert.Null(await ((IWorkspaceEmbeddingCacheStore)f.Store).ReadEmbeddingAsync(key, old, default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.NotAuthorized, (await f.Embed(scope:[old])).Disposition);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task CorruptOrAmbiguousEntryIsOnlyACacheMiss()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        f.CorruptCache("{\"Key\":{},\"Key\":{},\"Segments\":[]}");
        Assert.Null(await ((IWorkspaceEmbeddingCacheStore)f.Store).ReadEmbeddingAsync(f.Key(), f.Grant, default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        Assert.Equal(1, f.CountCache());
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task CancellationAndRetirementDoNotExposeOrWriteCachedVectors()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Cancelled, (await f.Embed(token:cts.Token)).Disposition);
        f.Owner.Retire();
        var result = await f.Embed();
        Assert.Equal(EmbedSelectedSearchHitDisposition.OwnerRetired, result.Disposition);
        Assert.Empty(result.Segments);
        Assert.Equal(1, f.Provider.Calls);
    }

    [Fact]
    public async Task CapacityIsBoundedAndFtsStillWorksWhenTheCacheIsFull()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var cache = (IWorkspaceEmbeddingCacheStore)f.Store;
        var entry = Assert.IsType<EmbeddingCacheEntry>(await cache.ReadEmbeddingAsync(f.Key(), f.Grant, default));
        Assert.DoesNotContain("synthetic alpha source", f.ReadCacheJson(), StringComparison.Ordinal);
        for (var i = 1; i < DerivedEmbeddingCacheStore.MaximumEntries; i++)
            Assert.True(await cache.SaveEmbeddingAsync(entry with { Key = entry.Key with { ModelRevision = "fixture-" + i } }, f.Grant, default));
        Assert.Equal(DerivedEmbeddingCacheStore.MaximumEntries, f.CountCache());
        Assert.False(await cache.SaveEmbeddingAsync(entry with { Key = entry.Key with { ModelRevision = "over-limit" } }, f.Grant, default));
        Assert.True(await cache.SaveEmbeddingAsync(entry, f.Grant, default));
        Assert.Equal(DerivedEmbeddingCacheStore.MaximumEntries, f.CountCache());
        Assert.Single(await f.Store.SearchAsync(f.Store.Id, "alpha", 10, [f.Grant.SourceId], default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed("model-rev-b")).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        Assert.Equal(DerivedEmbeddingCacheStore.MaximumEntries, f.CountCache());
    }

    [Fact]
    public async Task StructurallyValidButIncorrectOffsetsRequireFreshEmbedding()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var cache = (IWorkspaceEmbeddingCacheStore)f.Store;
        var entry = Assert.IsType<EmbeddingCacheEntry>(await cache.ReadEmbeddingAsync(f.Key(), f.Grant, default));
        var segment = Assert.Single(entry.Segments);
        Assert.True(await cache.SaveEmbeddingAsync(entry with { Segments = [segment with { EndUtf16 = segment.EndUtf16 - 1 }] }, f.Grant, default));
        var result = await f.Embed();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, result.Disposition);
        Assert.Equal(segment.EndUtf16, Assert.Single(result.Segments).EndUtf16);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task MidProviderRevokeDiscardsTheResultAndWritesNoVector()
    {
        await using var f = await Fixture.Create();
        f.Provider.BeforeResult = async () => await f.Store.DisableSourceAsync(f.Grant.SourceId);
        var result = await f.Embed();
        Assert.Equal(EmbedSelectedSearchHitDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Segments);
        Assert.Equal(0, f.CountCache());
        Assert.Equal(1, f.Provider.Calls);
    }

    [Fact]
    public async Task SnapshotKeepsAuthoritativeStateButNeverIncludesTheDerivedCache()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var target = f.Root + "-chosen-snapshot.sqlite";
        var result = await new CreateWorkspaceSnapshot().ExecuteAsync(WorkspaceId.Parse(f.Store.Id),
            (IWorkspaceSnapshotStore)f.Store, target, default);
        Assert.Equal(WorkspaceSnapshotStatus.Created, result.Status);
        Assert.Equal(0, Fixture.DatabaseScalar(target, "SELECT COUNT(*) FROM sqlite_master WHERE name='index_entries';"));
        Assert.Equal(1, Fixture.DatabaseScalar(target, "SELECT COUNT(*) FROM workspace_values WHERE key='user-note';"));
        Assert.Equal(1, f.CountCache());
        System.IO.File.Delete(target);
    }

    [Fact]
    public async Task CachedRankingFindsDocumentsWithoutFtsQueryAndDoesNotCallProviderAfterReopen()
    {
        await using var f = await Fixture.Create();
        await System.IO.File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "beta.md"), "synthetic beta source");
        await f.Index();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var beta = Assert.Single(await f.Store.SearchAsync(f.Store.Id, "beta", 10, [f.Grant.SourceId], default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(beta)).Disposition);
        Assert.Equal(2, f.Provider.Calls);
        Assert.Empty(await f.Store.SearchAsync(f.Store.Id, "absent", 10, [f.Grant.SourceId], default));
        await f.Reopen();

        var ranked = await f.Rank();
        Assert.Equal(CachedSemanticRankingDisposition.Ranked, ranked.Disposition);
        Assert.Equal(2, ranked.CachedCandidates);
        Assert.Equal(0, ranked.RejectedCandidates);
        Assert.Equal(new[] { "alpha.md", "beta.md" }, ranked.Hits.Select(x => x.Identity.RelativePath));
        Assert.All(ranked.Hits, x => Assert.Equal(1d, x.CosineSimilarity, 12));
        Assert.Equal(2, f.Provider.Calls);
        var otherModel = await f.Rank("different-revision");
        Assert.Equal(CachedSemanticRankingDisposition.Ranked, otherModel.Disposition);
        Assert.Empty(otherModel.Hits);
        Assert.Equal(0, otherModel.CachedCandidates);
        Assert.Empty((await f.Rank(scope: [])).Hits);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task CacheRankingRejectsChangedContentWithoutCallingProvider()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        await File.WriteAllTextAsync(f.File, "edited content");
        var ranked = await f.Rank();
        Assert.Equal(CachedSemanticRankingDisposition.Ranked, ranked.Disposition);
        Assert.Equal(1, ranked.CachedCandidates);
        Assert.Equal(1, ranked.RejectedCandidates);
        Assert.Empty(ranked.Hits);
        Assert.Equal(1, f.Provider.Calls);
    }

    [Fact]
    public async Task CachedRankingDoesNotAcceptCorruptOrFalseOffsetRecords()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var cache = (IWorkspaceEmbeddingCacheStore)f.Store;
        var entry = Assert.IsType<EmbeddingCacheEntry>(await cache.ReadEmbeddingAsync(f.Key(), f.Grant, default));
        var segment = Assert.Single(entry.Segments);
        Assert.True(await cache.SaveEmbeddingAsync(entry with { Segments = [segment with { EndUtf16 = segment.EndUtf16 - 1 }] }, f.Grant, default));
        var rejected = await f.Rank();
        Assert.Equal(1, rejected.RejectedCandidates);
        Assert.Empty(rejected.Hits);
        f.CorruptCache("{\"Key\":{},\"Key\":{},\"Segments\":[]}");
        Assert.Equal(CachedSemanticRankingDisposition.CacheUnavailable, (await f.Rank()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
    }

    [Fact]
    public async Task CachedRankingFailsClosedForRevokedScopeAndCancelOrRetirement()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        Assert.Equal(CachedSemanticRankingDisposition.NotAuthorized, (await f.Rank(scope: [f.Grant, f.Grant])).Disposition);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(CachedSemanticRankingDisposition.Cancelled, (await f.Rank(token: cts.Token)).Disposition);
        var old = f.Grant;
        await f.Store.DisableSourceAsync(old.SourceId);
        Assert.Empty((await f.Rank(scope:[old])).Hits);
        Assert.Equal(CachedSemanticRankingDisposition.CacheUnavailable, (await f.Rank(scope:[old])).Disposition);
        await f.Store.GrantSourceAsync(old.SourceId, old.Root);
        f.Grant = Assert.Single(await f.Store.ReadEnabledGrantsForTestAsync());
        Assert.Empty((await f.Rank()).Hits);
        f.Owner.Retire();
        Assert.Equal(CachedSemanticRankingDisposition.NotAuthorized, (await f.Rank()).Disposition);
        Assert.Equal(1, f.Provider.Calls);
    }

    [Fact]
    public async Task HybridUsesSemanticOnlyHitsAndRetainsFtsWhenCacheIsUnavailable()
    {
        await using var f = await Fixture.Create();
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "beta.md"), "synthetic beta source");
        await f.Index();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var beta = Assert.Single(await f.Store.SearchAsync(f.Store.Id, "beta", 10, [f.Grant.SourceId], default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(beta)).Disposition);
        var query = new SemanticQueryVectorProfile(f.Store.Id, "stub-model", "model-rev-a", 2, new float[] { 1, 2 });
        var hybrid = new SearchCachedHybridDocuments(new SearchDocuments(), new RankCachedSemanticDocuments(new OpenSearchHit(new MarkdownSourceScanner())));
        var result = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha", query, [f.Grant], 10);
        Assert.Equal(CachedHybridSearchDisposition.Succeeded, result.Disposition);
        Assert.True(result.UsedSemanticCache);
        Assert.Equal(SearchEvidenceSource.FullTextAndSemantic, result.Hits[0].Evidence);
        Assert.Equal("alpha.md", result.Hits[0].Hit.RelativePath);
        Assert.Equal(SearchEvidenceSource.Semantic, result.Hits[1].Evidence);
        Assert.Equal("beta.md", result.Hits[1].Hit.RelativePath);
        Assert.Empty(result.Hits[1].Hit.Snippet);
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "beta.md"), "new text");
        var fallback = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha", query, [f.Grant], 10);
        Assert.Equal(CachedHybridSearchDisposition.Succeeded, fallback.Disposition);
        Assert.False(fallback.UsedSemanticCache);
        Assert.Equal(1, fallback.CacheRanking!.RejectedCandidates);
        Assert.Equal(SearchEvidenceSource.FullText, Assert.Single(fallback.Hits).Evidence);
        var modelChanged = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha", query with { ModelRevision = "new-model" }, [f.Grant], 10);
        Assert.False(modelChanged.UsedSemanticCache);
        Assert.Equal(SearchEvidenceSource.FullText, Assert.Single(modelChanged.Hits).Evidence);
        var noModel = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha", null, [f.Grant], 10);
        Assert.Null(noModel.CacheRanking);
        Assert.Equal(SearchEvidenceSource.FullText, Assert.Single(noModel.Hits).Evidence);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task CachedRankingHonoursExplicitSourceScopeAndWorkspaceIdentity()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var otherRoot = Path.Combine(f.Root, "second-source");
        Directory.CreateDirectory(otherRoot);
        await File.WriteAllTextAsync(Path.Combine(otherRoot, "gamma.md"), "synthetic gamma source");
        var otherId = WorkspaceId.Create().Value;
        await f.Store.GrantSourceAsync(otherId, otherRoot);
        var other = Assert.Single(await f.Store.ReadEnabledGrantsForTestAsync(), g => g.SourceId == otherId);
        var scanner = new MarkdownSourceScanner();
        var scan = await scanner.ScanAsync(other.Root);
        await ((ISourceIndexer)f.Store).IndexCompleteSourceAsync(f.Store.Id, otherId,
            scan with { WorkspaceId = f.Store.Id, Grant = other }, default);
        var gamma = Assert.Single(await f.Store.SearchAsync(f.Store.Id, "gamma", 10, [otherId], default));
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded,
            (await new EmbedSelectedSearchHitWithCache(new OpenSearchHit(scanner), f.Provider)
                .ExecuteAsync(f.Store, f.Owner, gamma, [other], "stub-model", "model-rev-a", 2)).Disposition);
        var selected = await f.Rank(scope: [other]);
        Assert.Equal(otherId, Assert.Single(selected.Hits).Identity.SourceId);
        Assert.Equal(2, (await f.Rank(scope: [f.Grant, other])).Hits.Count);
        Assert.Equal(f.Grant.SourceId, Assert.Single((await f.Rank()).Hits).Identity.SourceId);
        var rank = new RankCachedSemanticDocuments(new OpenSearchHit(scanner));
        var wrong = await rank.ExecuteAsync(f.Store, f.Owner,
            new SemanticQueryVectorProfile(WorkspaceId.Create().Value, "stub-model", "model-rev-a", 2, new float[] { 1, 2 }),
            [other], 10);
        Assert.Equal(CachedSemanticRankingDisposition.NotAuthorized, wrong.Disposition);
        Assert.Empty(wrong.Hits);
        Assert.Equal(2, f.Provider.Calls);
    }

    [Fact]
    public async Task CandidateOverflowIsNeverSilentlyTruncatedIntoACompleteRanking()
    {
        await using var f = await Fixture.Create();
        const string content = "synthetic overflow";
        for (var i = 0; i <= RankTransientSemanticDocuments.MaximumCandidates; i++)
            await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, $"overflow-{i:D3}.md"), content);
        await f.Index();
        var cache = (IWorkspaceEmbeddingCacheStore)f.Store;
        var revision = DocumentRevision.Compute(content);
        for (var i = 0; i <= RankTransientSemanticDocuments.MaximumCandidates; i++)
        {
            var key = f.Key() with { RelativePath = $"overflow-{i:D3}.md", Revision = revision };
            Assert.True(await cache.SaveEmbeddingAsync(new(key, [new(0, content.Length, new float[] { 1, 2 })]), f.Grant, default));
        }
        var result = await f.Rank();
        Assert.Equal(CachedSemanticRankingDisposition.InputLimitExceeded, result.Disposition);
        Assert.Empty(result.Hits);
        var hybrid = new SearchCachedHybridDocuments(new SearchDocuments(), new RankCachedSemanticDocuments(new OpenSearchHit(new MarkdownSourceScanner())));
        var query = new SemanticQueryVectorProfile(f.Store.Id, "stub-model", "model-rev-a", 2, new float[] { 1, 2 });
        var fallback = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha", query, [f.Grant], 10);
        Assert.Equal(CachedHybridSearchDisposition.Succeeded, fallback.Disposition);
        Assert.False(fallback.UsedSemanticCache);
        Assert.Equal(CachedSemanticRankingDisposition.InputLimitExceeded, fallback.CacheRanking!.Disposition);
        Assert.Equal(SearchEvidenceSource.FullText, Assert.Single(fallback.Hits).Evidence);
        Assert.Equal(0, f.Provider.Calls);
    }

    [Fact]
    public async Task RevokeDuringSecondSemanticScanAlsoDiscardsEarlierFts()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.Embed()).Disposition);
        var scanner = new CallbackScanner(async call =>
        {
            if (call == 2) await f.Store.DisableSourceAsync(f.Grant.SourceId);
        });
        var hybrid = new SearchCachedHybridDocuments(new SearchDocuments(), new RankCachedSemanticDocuments(new OpenSearchHit(scanner)));
        var query = new SemanticQueryVectorProfile(f.Store.Id, "stub-model", "model-rev-a", 2, new float[] { 1, 2 });
        var result = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha", query, [f.Grant], 10);
        Assert.Equal(2, scanner.Calls);
        Assert.Equal(CachedHybridSearchDisposition.Unavailable, result.Disposition);
        Assert.False(result.UsedSemanticCache);
        Assert.Empty(result.Hits);
        Assert.Equal(1, f.Provider.Calls);
    }

    [Fact]
    public async Task SimilarityCutoffDoesNotMarkValidLowSimilarityAsIntegrityFailure()
    {
        await using var f = await Fixture.Create();
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "beta.md"), "synthetic snapshot source");
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "gamma.md"), "synthetic glossary source");
        await f.Index();
        f.Provider.SelectVector = input => input.Contains("glossary", StringComparison.Ordinal)
            ? [-1f, 0f] : [1f, 0f];
        foreach (var word in new[] { "alpha", "snapshot", "glossary" })
        {
            var hit = Assert.Single(await f.Store.SearchAsync(f.Store.Id, word, 10, [f.Grant.SourceId], default));
            Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(hit)).Disposition);
        }

        var rank = new RankCachedSemanticDocuments(new OpenSearchHit(new MarkdownSourceScanner()));
        var query = new SemanticQueryVectorProfile(f.Store.Id, "stub-model", "model-rev-a", 2, new float[] { 1, 0 });
        var result = await rank.ExecuteAsync(f.Store, f.Owner, query, [f.Grant], 10, minimumCosineSimilarity: .8);
        Assert.Equal(CachedSemanticRankingDisposition.Ranked, result.Disposition);
        Assert.Equal(3, result.CachedCandidates);
        Assert.Equal(0, result.RejectedCandidates);
        Assert.Equal(1, result.FilteredBySimilarity);
        Assert.Equal(new[] { "alpha.md", "beta.md" }, result.Hits.Select(x => x.Identity.RelativePath));
    }

    [Fact]
    public async Task FixedQuestionsCompareFtsAndCacheHybridWithExplicitCutoff()
    {
        await using var f = await Fixture.Create();
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "beta.md"), "synthetic snapshot source");
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "gamma.md"), "synthetic glossary source");
        await File.WriteAllTextAsync(Path.Combine(f.Grant.Root, "delta.md"), "synthetic copy source");
        await f.Index();
        f.Provider.SelectVector = input => input.Contains("glossary", StringComparison.Ordinal)
            ? [-1f, 0f] : [1f, 0f];
        // Three documents cached, fourth intentionally not embedded. Human fixture labels
        // are independent of whether the cache contains the document.
        foreach (var word in new[] { "alpha", "snapshot", "glossary" })
        {
            var hit = Assert.Single(await f.Store.SearchAsync(f.Store.Id, word, 10, [f.Grant.SourceId], default));
            Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, (await f.EmbedHit(hit)).Disposition);
        }
        Assert.Equal(3, f.CountCache());
        await f.Reopen();

        var fts = new SearchDocuments();
        var hybrid = new SearchCachedHybridDocuments(fts, new RankCachedSemanticDocuments(new OpenSearchHit(new MarkdownSourceScanner())));
        var questions = new[]
        {
            (Word: "alpha", Vector: new float[] { 1, 0 }, Relevant: new[] { "alpha.md", "beta.md", "delta.md" },
                Baseline: new[] { "alpha.md" }, Unfiltered: new[] { "alpha.md", "beta.md", "gamma.md" },
                Filtered: new[] { "alpha.md", "beta.md" }, Excluded: 1),
            (Word: "glossary", Vector: new float[] { -1, 0 }, Relevant: new[] { "gamma.md" },
                Baseline: new[] { "gamma.md" }, Unfiltered: new[] { "gamma.md", "alpha.md", "beta.md" },
                Filtered: new[] { "gamma.md" }, Excluded: 2),
            (Word: "unseen", Vector: new float[] { 0, 1 }, Relevant: Array.Empty<string>(),
                Baseline: Array.Empty<string>(), Unfiltered: new[] { "alpha.md", "beta.md", "gamma.md" },
                Filtered: Array.Empty<string>(), Excluded: 3)
        };
        foreach (var question in questions)
        {
            var profile = new SemanticQueryVectorProfile(f.Store.Id, "stub-model", "model-rev-a", 2, question.Vector);
            var baselineMs = new List<double>();
            var rawMs = new List<double>();
            var cutoffMs = new List<double>();
            string[] baseline = [], raw = [], cutoff = [];
            // First iteration warms up this query; five measured, interleaved calls per mode.
            for (int repeat = 0; repeat <= 5; repeat++)
            {
                var watch = Stopwatch.StartNew();
                var ftsResult = Assert.IsType<SearchSucceeded>(await fts.ExecuteAsync(f.Store, f.Store.Id,
                    question.Word, 10, [f.Grant.SourceId]));
                var ftsTime = watch.Elapsed.TotalMilliseconds;
                baseline = ftsResult.Hits.Select(h => h.RelativePath).ToArray();
                Assert.Equal(question.Baseline, baseline);

                watch.Restart();
                var rawResult = await hybrid.ExecuteAsync(f.Store, f.Owner, question.Word, profile, [f.Grant], 10);
                var rawTime = watch.Elapsed.TotalMilliseconds;
                Assert.Equal(CachedHybridSearchDisposition.Succeeded, rawResult.Disposition);
                Assert.True(rawResult.UsedSemanticCache);
                Assert.Equal(0, rawResult.CacheRanking!.RejectedCandidates);
                raw = rawResult.Hits.Select(h => h.Hit.RelativePath).ToArray();
                Assert.Equal(question.Unfiltered, raw);

                watch.Restart();
                var filteredResult = await hybrid.ExecuteAsync(f.Store, f.Owner, question.Word, profile, [f.Grant], 10,
                    minimumCosineSimilarity: .8);
                var cutoffTime = watch.Elapsed.TotalMilliseconds;
                Assert.Equal(CachedHybridSearchDisposition.Succeeded, filteredResult.Disposition);
                Assert.Equal(question.Filtered.Length != 0, filteredResult.UsedSemanticCache);
                Assert.Equal(3, filteredResult.CacheRanking!.CachedCandidates);
                Assert.Equal(0, filteredResult.CacheRanking.RejectedCandidates);
                Assert.Equal(question.Excluded, filteredResult.CacheRanking.FilteredBySimilarity);
                cutoff = filteredResult.Hits.Select(h => h.Hit.RelativePath).ToArray();
                Assert.Equal(question.Filtered, cutoff);

                if (repeat != 0)
                {
                    baselineMs.Add(ftsTime);
                    rawMs.Add(rawTime);
                    cutoffMs.Add(cutoffTime);
                }
            }
            Report(question.Word, "FTS", baseline, question.Relevant, baselineMs);
            Report(question.Word, "HybridRaw", raw, question.Relevant, rawMs);
            Report(question.Word, "HybridCutoff", cutoff, question.Relevant, cutoffMs);
        }
        // An explicit cutoff filters semantic contributions only. It must not hide a
        // lexical hit, even when every cached cosine is below the cutoff.
        var ftsRetained = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha",
            new(f.Store.Id, "stub-model", "model-rev-a", 2, new float[] { 0, 1 }), [f.Grant], 10,
            minimumCosineSimilarity: .8);
        Assert.Equal(CachedHybridSearchDisposition.Succeeded, ftsRetained.Disposition);
        Assert.False(ftsRetained.UsedSemanticCache);
        Assert.Equal(3, ftsRetained.CacheRanking!.FilteredBySimilarity);
        Assert.Equal(0, ftsRetained.CacheRanking.RejectedCandidates);
        var retained = Assert.Single(ftsRetained.Hits);
        Assert.Equal("alpha.md", retained.Hit.RelativePath);
        Assert.Equal(SearchEvidenceSource.FullText, retained.Evidence);

        var invalid = await hybrid.ExecuteAsync(f.Store, f.Owner, "alpha",
            new(f.Store.Id, "stub-model", "model-rev-a", 2, new float[] { 1, 0 }), [f.Grant], 10,
            minimumCosineSimilarity: double.NaN);
        Assert.Equal(CachedHybridSearchDisposition.Unavailable, invalid.Disposition);
        Assert.Empty(invalid.Hits);
        Assert.Equal(3, f.Provider.Calls); // no provider work during any search, including after reopen
    }

    private void Report(string query, string mode, string[] paths, string[] relevant, List<double> timings)
    {
        var tp = paths.Count(p => relevant.Contains(p, StringComparer.Ordinal));
        var fp = paths.Length - tp;
        var fn = relevant.Length - tp;
        var sorted = timings.Order().ToArray();
        output.WriteLine(FormattableString.Invariant(
            $"RESULT|{query}|{mode}|{string.Join(",", paths)}|TP={tp}|FP={fp}|FN={fn}|ms-min={sorted[0]:F3}|median={sorted[2]:F3}|max={sorted[4]:F3}"));
    }

    private sealed class CallbackScanner(Func<int, Task> onScan) : IMarkdownSourceScanner
    {
        public int Calls { get; private set; }
        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            await onScan(++Calls);
            return await new MarkdownSourceScanner().ScanAsync(root, cancellationToken, inspectedEntries);
        }
    }

    private sealed class ProviderStub : ILocalEmbeddingProvider
    {
        public int Calls { get; private set; }
        public Func<Task>? BeforeResult { get; set; }
        public Func<string, float[]> SelectVector { get; set; } = _ => [1f, 2f];
        public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest req, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            if (BeforeResult is not null) await BeforeResult();
            return new EmbeddingModelResponse(req.ModelId,
                req.Inputs.Select(input => (IReadOnlyList<float>)SelectVector(input)).ToArray());
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly WorkspaceId _workspace = WorkspaceId.Create();
        private readonly MarkdownSourceScanner _scanner = new();
        public string Root { get; } = MakeRoot();
        public string File => Path.Combine(Root, "source", "alpha.md");
        public WorkspaceStore Store { get; private set; } = null!;
        public SourceGrant Grant { get; set; } = null!;
        public SearchHit Hit { get; private set; } = null!;
        public IWorkspaceResources Owner { get; private set; } = null!;
        public ProviderStub Provider { get; } = new();
        public static async Task<Fixture> Create()
        {
            var f = new Fixture();
            Directory.CreateDirectory(Path.GetDirectoryName(f.File)!);
            await System.IO.File.WriteAllTextAsync(f.File, "synthetic alpha source");
            f.Store = await WorkspaceStore.OpenAsync(f.Root, f._workspace);
            await f.Store.SetAsync("user-note", "keep");
            await f.Store.GrantSourceAsync(WorkspaceId.Create().Value, Path.GetDirectoryName(f.File)!);
            f.Grant = Assert.Single(await f.Store.ReadEnabledGrantsForTestAsync());
            f.Owner = new WorkspaceResourcesFactory(f._scanner).Create(f.Store, [], default);
            await f.Index();
            return f;
        }
        public async Task Index()
        {
            var scan = await _scanner.ScanAsync(Grant.Root);
            Assert.Equal(ScanStatus.Complete, scan.Status);
            await ((ISourceIndexer)Store).IndexCompleteSourceAsync(Store.Id, Grant.SourceId,
                scan with { WorkspaceId = Store.Id, Grant = Grant }, default);
            Hit = Assert.Single(await Store.SearchAsync(Store.Id, "alpha", 10, [Grant.SourceId], default));
        }
        public async Task Reopen()
        {
            await Owner.DisposeAsync();
            Store = await WorkspaceStore.OpenAsync(Root, _workspace);
            Owner = new WorkspaceResourcesFactory(_scanner).Create(Store, [], default);
        }
        public Task<EmbeddedSearchHitResult> Embed(string revision = "model-rev-a", IReadOnlyCollection<SourceGrant>? scope = null,
            CancellationToken token = default) => new EmbedSelectedSearchHitWithCache(new OpenSearchHit(_scanner), Provider)
            .ExecuteAsync(Store, Owner, Hit, scope ?? [Grant], "stub-model", revision, 2, token);
        public Task<EmbeddedSearchHitResult> EmbedHit(SearchHit hit) =>
            new EmbedSelectedSearchHitWithCache(new OpenSearchHit(_scanner), Provider)
                .ExecuteAsync(Store, Owner, hit, [Grant], "stub-model", "model-rev-a", 2);
        public Task<CachedSemanticRankingResult> Rank(string revision = "model-rev-a",
            IReadOnlyCollection<SourceGrant>? scope = null, CancellationToken token = default) =>
            new RankCachedSemanticDocuments(new OpenSearchHit(_scanner)).ExecuteAsync(Store, Owner,
                new SemanticQueryVectorProfile(Store.Id, "stub-model", revision, 2, new float[] { 1, 2 }),
                scope ?? [Grant], 10, token);
        public EmbeddingCacheKey Key() => new(Store.Id, Hit.SourceId, Hit.RelativePath, Hit.Revision,
            Grant.Generation, Grant.Formats, "stub-model", "model-rev-a", 2);
        private string IndexPath => Path.Combine(Path.GetDirectoryName(Store.WorkspaceFilePath)!, "index.sqlite");
        public int CountCache() => DatabaseScalar(IndexPath, "SELECT COUNT(*) FROM index_entries WHERE key LIKE 'embedding.v1:%';");
        public int CountRawCacheEntries() => DatabaseScalar(IndexPath, "SELECT COUNT(*) FROM index_entries;");
        public void AddRawCacheKey(object key)
        {
            using var connection = new SqliteConnection("Data Source=" + IndexPath + ";Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO index_entries(key,value) VALUES($key,'{}');";
            command.Parameters.AddWithValue("$key", key);
            command.ExecuteNonQuery();
        }
        public int CountAuthoritativeCache() => DatabaseScalar(Store.WorkspaceFilePath, "SELECT COUNT(*) FROM workspace_values WHERE key LIKE 'embedding.v1:%';");
        internal static int DatabaseScalar(string path,string sql)
        {
            using var c = new SqliteConnection("Data Source=" + path + ";Pooling=False");
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt32(cmd.ExecuteScalar());
        }
        public string ReadCacheJson()
        {
            using var c = new SqliteConnection("Data Source=" + IndexPath + ";Pooling=False");
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT value FROM index_entries WHERE key LIKE 'embedding.v1:%' LIMIT 1;";
            return (string)cmd.ExecuteScalar()!;
        }
        public void CorruptCache(string json)
        {
            using var c = new SqliteConnection("Data Source=" + IndexPath + ";Pooling=False");
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE index_entries SET value=$json WHERE key LIKE 'embedding.v1:%';";
            cmd.Parameters.AddWithValue("$json", json); Assert.Equal(1,cmd.ExecuteNonQuery());
        }
        public async ValueTask DisposeAsync()
        {
            if (Owner is not null) await Owner.DisposeAsync();
            Directory.Delete(Root,true);
        }
        private static string MakeRoot()
        {
            var path = Path.Combine(Path.GetTempPath(),"maiksb-embedding-cache-tests",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            var full = Path.GetFullPath(path);
            var current = Path.GetPathRoot(full)!;
            foreach (var component in Path.GetRelativePath(current,full).Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(current,component);
                current = new DirectoryInfo(candidate).ResolveLinkTarget(true)?.FullName ?? candidate;
            }
            return current;
        }
    }
}
