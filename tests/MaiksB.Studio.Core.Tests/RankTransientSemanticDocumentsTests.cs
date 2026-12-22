using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class RankTransientSemanticDocumentsTests
{
    private const string Workspace = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Source = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Root = "/synthetic/source";
    private const string Model = "synthetic-embedder";
    private const string ModelRevision = "fixture-revision-7";
    private static readonly SourceGrant Grant = new(Source, Root, true);

    [Fact]
    public async Task RanksTransientAuthorizedVectorsByBestSegmentCosineAndStableIdentityTieBreak()
    {
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var segmentBestContent = "segment best" + new string('x', 2048 - "segment best".Length) + "relevant vector";
        var scanner = new MutableScanner(new Dictionary<string, string>
        {
            ["z-equal.md"] = "equal z", ["a-equal.md"] = "equal a", ["best.md"] = "best vector",
            ["relevant.md"] = "relevant vector", ["segment-best.md"] = segmentBestContent
        });
        var provider = new FixtureProvider();
        var embed = new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider);
        var z = await EmbedAsync(embed, session, owner, scanner.ContentFor("z-equal.md"), "z-equal.md");
        var a = await EmbedAsync(embed, session, owner, scanner.ContentFor("a-equal.md"), "a-equal.md");
        var best = await EmbedAsync(embed, session, owner, scanner.ContentFor("best.md"), "best.md");
        var relevant = await EmbedAsync(embed, session, owner, scanner.ContentFor("relevant.md"), "relevant.md");
        var segmentBest = await EmbedAsync(embed, session, owner, scanner.ContentFor("segment-best.md"), "segment-best.md");
        var query = await new EmbedDocument(provider).ExecuteAsync(WorkspaceId.Parse(Workspace), Source,
            "query vector", Model, ModelRevision);
        var queryVector = Assert.Single(query.Segments).Vector;
        var callsBeforeRanking = provider.CallCount;

        var ranked = await new RankTransientSemanticDocuments(new OpenSearchHit(scanner)).ExecuteAsync(session, owner,
            new SemanticQueryVectorProfile(Workspace, query.ModelId, query.ModelRevision, query.Dimensions, queryVector),
            [z, a, best, relevant, segmentBest], [Grant], 10);

        Assert.False(ranked.IsCancelled);
        Assert.False(ranked.InputLimitExceeded);
        Assert.Equal(0, ranked.RejectedCandidateCount);
        Assert.Equal(new[] { "best.md", "relevant.md", "segment-best.md", "a-equal.md", "z-equal.md" },
            ranked.Hits.Select(item => item.Identity.RelativePath));
        var similarities = ranked.Hits.Select(item => item.CosineSimilarity).ToArray();
        Assert.Equal(1d, similarities[0]);
        Assert.InRange(Math.Abs(similarities[1] - 0.8d), 0d, 1e-6);
        Assert.InRange(Math.Abs(similarities[2] - 0.8d), 0d, 1e-6);
        Assert.Equal(new[] { 0d, 0d }, similarities[3..]);
        Assert.Equal(callsBeforeRanking, provider.CallCount);
    }

    [Fact]
    public async Task StaleRevokedWrongModelAndDuplicateCandidatesCannotEnterRanking()
    {
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var scanner = new MutableScanner(new Dictionary<string, string>
        {
            ["current.md"] = "relevant vector", ["stale.md"] = "old vector", ["revoked.md"] = "relevant vector"
        });
        var provider = new FixtureProvider();
        var embed = new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider);
        var current = await EmbedAsync(embed, session, owner, scanner.ContentFor("current.md"), "current.md");
        var stale = await EmbedAsync(embed, session, owner, scanner.ContentFor("stale.md"), "stale.md");
        var otherModel = await new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider).ExecuteAsync(session,
            owner, Workspace, new SearchHit(Workspace, Source, "revoked.md",
                DocumentRevision.Compute(scanner.ContentFor("revoked.md")), "synthetic"), [Grant], "other-model", ModelRevision);
        scanner.SetContent("stale.md", "now different revision");
        var query = await new EmbedDocument(provider).ExecuteAsync(WorkspaceId.Parse(Workspace), Source,
            "query vector", Model, ModelRevision);

        var ranked = await new RankTransientSemanticDocuments(new OpenSearchHit(scanner)).ExecuteAsync(session, owner,
            new SemanticQueryVectorProfile(Workspace, query.ModelId, query.ModelRevision, query.Dimensions,
                Assert.Single(query.Segments).Vector), [current, stale, otherModel], [Grant], 10);

        Assert.Equal("current.md", Assert.Single(ranked.Hits).Identity.RelativePath);
        Assert.Equal(2, ranked.RejectedCandidateCount);
        var duplicate = await new RankTransientSemanticDocuments(new OpenSearchHit(scanner)).ExecuteAsync(session, owner,
            new SemanticQueryVectorProfile(Workspace, query.ModelId, query.ModelRevision, query.Dimensions,
                Assert.Single(query.Segments).Vector), [current, current], [Grant], 10);
        Assert.Empty(duplicate.Hits);
        Assert.Equal(2, duplicate.RejectedCandidateCount);
        session.SetGrants([]);
        var revoked = await new RankTransientSemanticDocuments(new OpenSearchHit(scanner)).ExecuteAsync(session, owner,
            new SemanticQueryVectorProfile(Workspace, query.ModelId, query.ModelRevision, query.Dimensions,
                Assert.Single(query.Segments).Vector), [current], [Grant], 10);
        Assert.Empty(revoked.Hits);
        Assert.Equal(1, revoked.RejectedCandidateCount);
    }

    [Fact]
    public async Task CancellationReturnsNoPartialRanking()
    {
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var scanner = new MutableScanner(new Dictionary<string, string> { ["one.md"] = "relevant vector" });
        var provider = new FixtureProvider();
        var embed = new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider);
        var candidate = await EmbedAsync(embed, session, owner, scanner.ContentFor("one.md"), "one.md");
        var query = await new EmbedDocument(provider).ExecuteAsync(WorkspaceId.Parse(Workspace), Source,
            "query vector", Model, ModelRevision);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await new RankTransientSemanticDocuments(new OpenSearchHit(scanner)).ExecuteAsync(session, owner,
            new SemanticQueryVectorProfile(Workspace, query.ModelId, query.ModelRevision, query.Dimensions,
                Assert.Single(query.Segments).Vector), [candidate], [Grant], 1, cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Empty(result.Hits);
    }

    [Fact]
    public async Task ZeroNormCandidatesAreRejectedAndCandidateBoundIsAllOrNothing()
    {
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var scanner = new MutableScanner(new Dictionary<string, string> { ["zero.md"] = "zero vector" });
        var provider = new FixtureProvider();
        var embed = new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider);
        var zero = await EmbedAsync(embed, session, owner, scanner.ContentFor("zero.md"), "zero.md");
        var query = await new EmbedDocument(provider).ExecuteAsync(WorkspaceId.Parse(Workspace), Source,
            "query vector", Model, ModelRevision);
        var profile = new SemanticQueryVectorProfile(Workspace, query.ModelId, query.ModelRevision, query.Dimensions,
            Assert.Single(query.Segments).Vector);
        var ranker = new RankTransientSemanticDocuments(new OpenSearchHit(scanner));

        var zeroRank = await ranker.ExecuteAsync(session, owner, profile, [zero], [Grant], 10);
        var tooMany = await ranker.ExecuteAsync(session, owner, profile,
            Enumerable.Repeat(zero, RankTransientSemanticDocuments.MaximumCandidates + 1).ToArray(), [Grant], 10);

        Assert.Empty(zeroRank.Hits);
        Assert.Equal(1, zeroRank.RejectedCandidateCount);
        Assert.True(tooMany.InputLimitExceeded);
        Assert.Empty(tooMany.Hits);
        await Assert.ThrowsAsync<ArgumentException>(() => ranker.ExecuteAsync(session, owner,
            profile with { Vector = new[] { 0f, 0f } }, [zero], [Grant], 10));
    }

    private static async Task<EmbeddedSearchHitResult> EmbedAsync(EmbedSelectedSearchHit embed, TestSession session,
        TestOwner owner, string content, string path)
    {
        var hit = new SearchHit(Workspace, Source, path, DocumentRevision.Compute(content), "synthetic snippet");
        return await embed.ExecuteAsync(session, owner, Workspace, hit, [Grant], Model, ModelRevision);
    }

    private sealed class MutableScanner(Dictionary<string, string> initial) : IMarkdownSourceScanner
    {
        private readonly Dictionary<string, string> _content = new(initial, StringComparer.Ordinal);
        public string ContentFor(string path) => _content[path];
        public void SetContent(string path, string content) => _content[path] = content;
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken,
            IProgress<string>? inspectedEntries = null) => Task.FromResult(new MarkdownScanResult(ScanStatus.Complete,
                _content.OrderBy(item => item.Key, StringComparer.Ordinal)
                    .Select(item => new MarkdownDocument(item.Key, item.Value)).ToArray(), SourcePath: Root));
    }

    private sealed class FixtureProvider : ILocalEmbeddingProvider
    {
        private int _callCount;
        public int CallCount => Volatile.Read(ref _callCount);
        public Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _callCount);
            IReadOnlyList<IReadOnlyList<float>> vectors = request.Inputs.Select(text =>
                (IReadOnlyList<float>)(text switch
                {
                    "query vector" => [1f, 0f],
                    "best vector" => [1f, 0f],
                    var value when value.StartsWith("segment best", StringComparison.Ordinal) => [0f, 1f],
                    "zero vector" => [0f, 0f],
                    "equal z" or "equal a" => [0f, 1f],
                    "relevant vector" => [0.8f, 0.6f],
                    _ => [-1f, 0f]
                })).ToArray();
            return Task.FromResult(new EmbeddingModelResponse(request.ModelId, vectors));
        }
    }

    private sealed class TestSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceSession
    {
        private IReadOnlyList<SourceGrant> _grants = grants;
        public string Id { get; } = id;
        public void SetGrants(IReadOnlyList<SourceGrant> value) => _grants = value;
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult(_grants);
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit, IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SearchHit>>([]);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.FromResult(SourceIndexCleanupDisposition.Completed);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => Task.FromResult(BookmarkSaveStatus.SourceNotAuthorized);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BookmarkReference>>([]);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class TestOwner(IWorkspaceSession session) : IWorkspaceResources, IWorkspaceRetirementState
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed => false;
        public bool IsRetired => false;
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => true;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
