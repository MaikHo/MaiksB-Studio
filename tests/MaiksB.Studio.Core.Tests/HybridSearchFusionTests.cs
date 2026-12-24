using MaiksB.Studio.Core.Search;

namespace MaiksB.Studio.Core.Tests;

public sealed class HybridSearchFusionTests
{
    private readonly HybridSearchFusion _fusion = new();

    [Fact]
    public void Execute_MissingIncompleteOrIncompatibleSemanticListPreservesFullTextOrder()
    {
        var first = Hit("a.md", "r1");
        var second = Hit("b.md", "r2");
        var context = Context(first, second);
        var fullText = new[] { first, second };
        var incompatible = List(("c.md", "r3")) with { ModelRevision = "different" };

        var missing = _fusion.Execute(context, fullText, null, 10);
        var incomplete = _fusion.Execute(context, fullText,
            List(("c.md", "r3")) with { IsComplete = false }, 10);
        var changedModel = _fusion.Execute(context, fullText, incompatible, 10);

        Assert.Equal(new[] { first, second }, missing.Hits.Select(item => item.Hit));
        Assert.Equal(SemanticRankingStatus.FullTextOnly, missing.SemanticRankingStatus);
        Assert.Equal(new[] { first, second }, incomplete.Hits.Select(item => item.Hit));
        Assert.Equal(SemanticRankingStatus.RejectedIncomplete, incomplete.SemanticRankingStatus);
        Assert.Equal(new[] { first, second }, changedModel.Hits.Select(item => item.Hit));
        Assert.Equal(SemanticRankingStatus.RejectedIncompatible, changedModel.SemanticRankingStatus);
    }

    [Fact]
    public void Execute_AcceptsCompleteEmptySemanticListAsAValidHybridRanking()
    {
        var first = Hit("a.md", "r1");

        var result = _fusion.Execute(Context(first), [first], List(), 10);

        Assert.Equal(SemanticRankingStatus.AcceptedComplete, result.SemanticRankingStatus);
        Assert.Equal(new[] { first }, result.Hits.Select(item => item.Hit));
    }

    [Fact]
    public void Execute_RejectsSemanticListThatExceedsInputBoundAndPreservesFtsOrder()
    {
        var first = Hit("a.md", "r1");
        var second = Hit("b.md", "r2");
        var candidates = Enumerable.Range(0, HybridSearchFusion.MaximumInputCandidates + 1)
            .Select(index => new SemanticRankCandidate(KeyOf(Hit($"{index}.md", $"r{index}")), "candidate"))
            .ToArray();
        var countedCandidates = new CountingSemanticCandidates(candidates);
        var tooMany = new SemanticRankList("workspace", "model-a", "model-rev-1", true, countedCandidates);

        var result = _fusion.Execute(Context(first, second), [first, second], tooMany, 10);

        Assert.Equal(SemanticRankingStatus.RejectedTooManyCandidates, result.SemanticRankingStatus);
        Assert.Equal(new[] { first, second }, result.Hits.Select(item => item.Hit));
        Assert.Equal(1d / 61, result.Hits[0].ReciprocalRankScore);
        Assert.Equal(1d / 62, result.Hits[1].ReciprocalRankScore);
        Assert.Equal(HybridSearchFusion.MaximumInputCandidates + 1, countedCandidates.EnumerationCount);
    }

    [Fact]
    public void Execute_AcceptsExactlyMaximumSemanticCandidates()
    {
        var hits = Enumerable.Range(0, HybridSearchFusion.MaximumInputCandidates)
            .Select(index => Hit($"{index}.md", $"r{index}")).ToArray();
        var list = List(hits.Select(hit => (Hit: hit, Snippet: hit.Snippet)).ToArray());

        var result = _fusion.Execute(Context(hits), [], list, 100);

        Assert.Equal(SemanticRankingStatus.AcceptedComplete, result.SemanticRankingStatus);
        Assert.Equal(HybridSearchFusion.MaximumInputCandidates, result.Hits.Count);
    }

    [Fact]
    public void Execute_RejectsNullCandidateCollectionAsInvalid()
    {
        var first = Hit("a.md", "r1");
        var invalid = new SemanticRankList("workspace", "model-a", "model-rev-1", true, null!);

        var result = _fusion.Execute(Context(first), [first], invalid, 10);

        Assert.Equal(SemanticRankingStatus.RejectedInvalidCandidates, result.SemanticRankingStatus);
        Assert.Equal(new[] { first }, result.Hits.Select(item => item.Hit));
    }

    [Fact]
    public void Execute_UsesOneSemanticSnapshotBeforeFullTextEnumerationCanMutateTheList()
    {
        var first = Hit("full-text.md", "r1");
        var initialSemantic = Hit("semantic-0.md", "r0");
        var legacyCandidates = new List<SemanticRankCandidate> { new(KeyOf(initialSemantic), "initial") };
        var additions = Enumerable.Range(1, HybridSearchFusion.MaximumInputCandidates)
            .Select(index => new SemanticRankCandidate(KeyOf(Hit($"semantic-{index}.md", $"r{index}")), "late"))
            .ToArray();

        // Reproduce the previous Count -> FTS enumeration -> ToArray sequence: it checked one candidate,
        // then observed 101 when it later enumerated the mutable list for fusion.
        var legacyCountAccepted = legacyCandidates.Count <= HybridSearchFusion.MaximumInputCandidates;
        _ = new MutatingFullTextHits([first], () => legacyCandidates.AddRange(additions)).ToArray();
        var legacyFusionCandidates = legacyCandidates.ToArray();

        var candidates = new List<SemanticRankCandidate> { new(KeyOf(initialSemantic), "initial") };
        var context = Context([first, initialSemantic, .. additions.Select(candidate => new SearchHit(
            candidate.Document.WorkspaceId, candidate.Document.SourceId, candidate.Document.RelativePath,
            candidate.Document.Revision, candidate.Snippet))]);
        var semantic = new SemanticRankList("workspace", "model-a", "model-rev-1", true,
            new CountingSemanticCandidates(candidates));
        var fullText = new MutatingFullTextHits([first], () => candidates.AddRange(additions));

        var result = _fusion.Execute(context, fullText, semantic, 100);

        Assert.True(legacyCountAccepted);
        Assert.Equal(HybridSearchFusion.MaximumInputCandidates + 1, legacyFusionCandidates.Length);
        Assert.Equal(HybridSearchFusion.MaximumInputCandidates + 1, candidates.Count);
        Assert.Equal(SemanticRankingStatus.AcceptedComplete, result.SemanticRankingStatus);
        Assert.Equal(new[] { "full-text.md", "semantic-0.md" }, result.Hits.Select(item => item.Hit.RelativePath));
        Assert.Equal(new[] { 1d / 61, 1d / 61 }, result.Hits.Select(item => item.ReciprocalRankScore));
    }

    [Fact]
    public void Execute_SemanticEnumerationCannotBroadenInitialSourceOrRevisionScope()
    {
        var first = Hit("allowed.md", "r1");
        var wrongSource = new SearchHit("workspace", "other", "other.md", "r2", "synthetic");
        var wrongRevision = Hit("allowed.md", "r2");
        var sources = new HashSet<string>(StringComparer.Ordinal) { "source" };
        var expected = new HashSet<SearchDocumentKey> { KeyOf(first) };
        var context = new HybridSearchContext("workspace", sources, "model-a", "model-rev-1", expected);
        var candidates = new CountingSemanticCandidates([
            new(KeyOf(wrongSource), "synthetic"), new(KeyOf(wrongRevision), "synthetic")], _ =>
        {
            sources.Add("other");
            expected.Add(KeyOf(wrongSource));
            expected.Add(KeyOf(wrongRevision));
        });
        var semantic = new SemanticRankList("workspace", "model-a", "model-rev-1", true, candidates);

        var result = _fusion.Execute(context, [first], semantic, 10);

        Assert.Contains("other", sources);
        Assert.Contains(KeyOf(wrongRevision), expected);
        Assert.Equal(new[] { first }, result.Hits.Select(x => x.Hit));
    }

    [Fact]
    public void Execute_CancellationDuringSemanticSnapshotPublishesNoHitsOrFtsEnumeration()
    {
        using var cancellation = new CancellationTokenSource();
        var candidate = new SemanticRankCandidate(KeyOf(Hit("semantic.md", "r1")), "candidate");
        var candidates = new CountingSemanticCandidates([candidate], count =>
        {
            if (count == 1) cancellation.Cancel();
        });
        var fullText = new MutatingFullTextHits([Hit("full-text.md", "r2")], () => { });
        var semantic = new SemanticRankList("workspace", "model-a", "model-rev-1", true, candidates);

        var result = _fusion.Execute(Context(Hit("full-text.md", "r2"), Hit("semantic.md", "r1")), fullText,
            semantic, 10, cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Equal(SemanticRankingStatus.Cancelled, result.SemanticRankingStatus);
        Assert.Empty(result.Hits);
        Assert.Equal(0, fullText.EnumerationCount);
    }

    [Fact]
    public void Execute_ReportsCompatibleCompleteRankingWithSemanticOnlyCandidates()
    {
        var candidate = Hit("semantic.md", "r1");

        var result = _fusion.Execute(Context(candidate), [], List((candidate, "synthetic")), 10);

        Assert.Equal(SemanticRankingStatus.AcceptedComplete, result.SemanticRankingStatus);
        Assert.Single(result.Hits);
    }

    [Fact]
    public void Execute_CombinesSharedEvidenceAndAppliesResultLimit()
    {
        var first = Hit("a.md", "r1");
        var second = Hit("b.md", "r2");
        var third = Hit("c.md", "r3");

        var result = _fusion.Execute(Context(first, second, third), [first, second, third],
            List(("b.md", "r2"), ("a.md", "r1")), 2);

        Assert.Equal(SemanticRankingStatus.AcceptedComplete, result.SemanticRankingStatus);
        Assert.Equal(new[] { "a.md", "b.md" }, result.Hits.Select(item => item.Hit.RelativePath));
        Assert.Equal(SearchEvidenceSource.FullTextAndSemantic, result.Hits[0].Evidence);
        Assert.Equal(1d / 61 + 1d / 62, result.Hits[0].ReciprocalRankScore);
        Assert.Equal(2, result.Hits.Count);
    }

    [Fact]
    public void Execute_UsesStableFullTextOrderForEqualReciprocalRankScores()
    {
        var first = Hit("a.md", "r1");
        var second = Hit("b.md", "r2");

        var result = _fusion.Execute(Context(first, second), [first, second],
            List(("b.md", "r2"), ("a.md", "r1")), 10);

        Assert.Equal(new[] { "a.md", "b.md" }, result.Hits.Select(item => item.Hit.RelativePath));
        Assert.Equal(result.Hits[0].ReciprocalRankScore, result.Hits[1].ReciprocalRankScore);
    }

    [Fact]
    public void Execute_CountsDuplicateIdentityOnlyAtFirstRankInEachList()
    {
        var first = Hit("a.md", "r1");
        var second = Hit("b.md", "r2");

        var result = _fusion.Execute(Context(first, second), [first, first, second],
            List(("a.md", "r1"), ("a.md", "r1"), ("b.md", "r2")), 10);

        Assert.Equal(2, result.Hits.Count);
        Assert.Equal("a.md", result.Hits[0].Hit.RelativePath);
        Assert.Equal(1d / 61 + 1d / 61, result.Hits[0].ReciprocalRankScore);
        Assert.Equal(1d / 62 + 1d / 62, result.Hits[1].ReciprocalRankScore);
    }

    [Fact]
    public void Execute_KeepsIdenticalPathsFromDifferentAllowedSourcesSeparate()
    {
        var first = new SearchHit("workspace", "source-a", "same.md", "r1", "a");
        var second = new SearchHit("workspace", "source-b", "same.md", "r1", "b");
        var result = _fusion.Execute(Context([first, second], ["source-a", "source-b"]), [],
            List((first, "one"), (second, "two")), 10);

        Assert.Equal(2, result.Hits.Count);
        Assert.Equal(new[] { "source-a", "source-b" }, result.Hits.Select(item => item.Hit.SourceId));
    }

    [Fact]
    public void Execute_RejectsForeignWorkspaceGrantAndUnprovenOrChangedRevision()
    {
        var expected = Hit("same.md", "r1");
        var foreignWorkspace = new SearchHit("other-workspace", "source", "x.md", "r1", "foreign");
        var foreignGrant = new SearchHit("workspace", "other-source", "y.md", "r2", "grant");
        var unprovenRevision = new SearchHit("workspace", "source", "same.md", "r2", "stale");
        var context = Context([expected]);

        var result = _fusion.Execute(context, [], List((foreignWorkspace, "x"), (foreignGrant, "y"),
            (unprovenRevision, "stale")), 10);

        Assert.Empty(result.Hits);
    }

    [Fact]
    public void Execute_InvalidSemanticCandidatesDoNotChangeAllowedRanksOrLimitedOutput()
    {
        var first = Hit("a.md", "r1");
        var middle = Hit("middle.md", "r2");
        var second = Hit("b.md", "r3");
        var context = Context(first, middle, second);
        var fullText = new[] { first, middle, second };
        var foreignWorkspace = new SearchHit("other-workspace", "source", "foreign.md", "r4", "foreign");
        var staleRevision = new SearchHit("workspace", "source", "unproven.md", "r5", "stale");
        var unallowedSource = new SearchHit("workspace", "unallowed", "outside.md", "r6", "outside");

        var clean = _fusion.Execute(context, fullText, List((second, "b"), (first, "a")), 2);
        var contaminated = _fusion.Execute(context, fullText,
            List((foreignWorkspace, "foreign"), (second, "b"), (staleRevision, "stale"),
                (unallowedSource, "outside"), (first, "a")), 2);

        Assert.Equal(clean.Hits.Select(Describe), contaminated.Hits.Select(Describe));
        Assert.Equal(new[] { "a.md", "b.md" }, contaminated.Hits.Select(item => item.Hit.RelativePath));
    }

    [Fact]
    public void Execute_FiltersFullTextHitsOutsideExplicitWorkspaceAndSourceScope()
    {
        var permitted = Hit("allowed.md", "r1");
        var foreignWorkspace = new SearchHit("other-workspace", "source", "foreign.md", "r1", "foreign");
        var foreignSource = new SearchHit("workspace", "other-source", "other.md", "r2", "outside");

        var result = _fusion.Execute(Context(permitted), [foreignWorkspace, foreignSource, permitted], null, 10);

        Assert.Equal(new[] { permitted }, result.Hits.Select(item => item.Hit));
    }

    [Fact]
    public void Execute_KeepsDifferentRevisionsAsSeparateIdentities()
    {
        var oldRevision = Hit("same.md", "old-revision");
        var currentRevision = Hit("same.md", "current-revision");
        var result = _fusion.Execute(Context([currentRevision]), [oldRevision],
            List((currentRevision, "current")), 10);

        Assert.Equal(2, result.Hits.Count);
        Assert.Contains(result.Hits, item => item.Hit.Revision == "old-revision" && item.Evidence == SearchEvidenceSource.FullText);
        Assert.Contains(result.Hits, item => item.Hit.Revision == "current-revision" && item.Evidence == SearchEvidenceSource.Semantic);
    }

    [Fact]
    public void Execute_RejectsSemanticOnlyCandidateAfterModelContextChange()
    {
        var candidate = Hit("new.md", "r1");
        var list = List((candidate, "synthetic")) with { ModelId = "other-model" };

        var result = _fusion.Execute(Context([candidate]), [], list, 10);

        Assert.Empty(result.Hits);
    }

    [Fact]
    public void Execute_EmitsSemanticOnlyHitOnlyAfterPositiveScopeAndRevisionMatch()
    {
        var authorized = Hit("allowed.md", "r1");
        var unproven = Hit("unproven.md", "r2");
        var context = Context([authorized]);

        var result = _fusion.Execute(context, [], List((authorized, "accepted"), (unproven, "not expected")), 10);

        var only = Assert.Single(result.Hits);
        Assert.Equal(authorized.WorkspaceId, only.Hit.WorkspaceId);
        Assert.Equal(authorized.SourceId, only.Hit.SourceId);
        Assert.Equal(authorized.RelativePath, only.Hit.RelativePath);
        Assert.Equal(authorized.Revision, only.Hit.Revision);
        Assert.Equal("accepted", only.Hit.Snippet);
        Assert.Equal(SearchEvidenceSource.Semantic, only.Evidence);
    }

    [Fact]
    public void Execute_CancellationReturnsNoPartialHits()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = _fusion.Execute(Context(Hit("a.md", "r1")), [Hit("a.md", "r1")], null, 10,
            cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Empty(result.Hits);
        Assert.Equal(SemanticRankingStatus.Cancelled, result.SemanticRankingStatus);
    }

    private static SearchHit Hit(string path, string revision) => new("workspace", "source", path, revision, path);

    private static HybridSearchContext Context(params SearchHit[] hits) => Context(hits, ["source"]);

    private static HybridSearchContext Context(IReadOnlyCollection<SearchHit> hits, IReadOnlyCollection<string> sources) =>
        new("workspace", sources, "model-a", "model-rev-1",
            hits.Select(KeyOf).ToHashSet());

    private static SemanticRankList List(params (SearchHit Hit, string Snippet)[] candidates) =>
        new("workspace", "model-a", "model-rev-1", true,
            candidates.Select(item => new SemanticRankCandidate(KeyOf(item.Hit), item.Snippet)).ToArray());

    private static SemanticRankList List() => new("workspace", "model-a", "model-rev-1", true,
        Array.Empty<SemanticRankCandidate>());

    private static SemanticRankList List(params (string Path, string Revision)[] candidates) =>
        new("workspace", "model-a", "model-rev-1", true,
            candidates.Select(item => new SemanticRankCandidate(
                new SearchDocumentKey("workspace", "source", item.Path, item.Revision), item.Path)).ToArray());

    private static SearchDocumentKey KeyOf(SearchHit hit) =>
        new(hit.WorkspaceId, hit.SourceId, hit.RelativePath, hit.Revision);

    private static (SearchHit Hit, SearchEvidenceSource Evidence, double Score) Describe(HybridSearchHit hit) =>
        (hit.Hit, hit.Evidence, hit.ReciprocalRankScore);

    private sealed class CountingSemanticCandidates(IReadOnlyList<SemanticRankCandidate> items,
        Action<int>? afterYield = null) : IReadOnlyList<SemanticRankCandidate>
    {
        public int EnumerationCount { get; private set; }
        public int Count => items.Count;
        public SemanticRankCandidate this[int index] => items[index];

        public IEnumerator<SemanticRankCandidate> GetEnumerator()
        {
            foreach (var item in items)
            {
                EnumerationCount++;
                yield return item;
                afterYield?.Invoke(EnumerationCount);
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class MutatingFullTextHits(IReadOnlyList<SearchHit> hits, Action onEnumeration) : IReadOnlyList<SearchHit>
    {
        public int EnumerationCount { get; private set; }
        public int Count => hits.Count;
        public SearchHit this[int index] => hits[index];

        public IEnumerator<SearchHit> GetEnumerator()
        {
            EnumerationCount++;
            onEnumeration();
            return hits.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
