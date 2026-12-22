namespace MaiksB.Studio.Core.Search;

/// <summary>Complete identity shared by ranked evidence, including the exact document revision.</summary>
public sealed record SearchDocumentKey(string WorkspaceId, string SourceId, string RelativePath, string Revision);

/// <summary>The caller's explicit workspace, allowed source scope, selected model, and expected revisions.</summary>
/// <remarks>This value carries caller evidence; it does not read grants or independently establish authorization.</remarks>
public sealed record HybridSearchContext(string WorkspaceId, IReadOnlyCollection<string> AuthorizedSourceIds,
    string ModelId, string ModelRevision, IReadOnlySet<SearchDocumentKey> ExpectedSemanticDocuments);

/// <summary>One synthetic or provider-produced semantic rank candidate, with explicit document provenance.</summary>
public sealed record SemanticRankCandidate(SearchDocumentKey Document, string Snippet);

/// <summary>A bounded semantic ranking list tied to one selected model and revision context.</summary>
public sealed record SemanticRankList(string WorkspaceId, string ModelId, string ModelRevision,
    bool IsComplete, IReadOnlyList<SemanticRankCandidate> Candidates);

/// <summary>Evidence present in the contributing ranking lists.</summary>
public enum SearchEvidenceSource
{
    /// <summary>The candidate appeared in the FTS ranking.</summary>
    FullText,
    /// <summary>The candidate appeared in the validated semantic ranking.</summary>
    Semantic,
    /// <summary>The candidate appeared in both rankings.</summary>
    FullTextAndSemantic
}

/// <summary>A fused candidate retaining its original revision-bound hit and evidence provenance.</summary>
public sealed record HybridSearchHit(SearchHit Hit, SearchEvidenceSource Evidence, double ReciprocalRankScore);

/// <summary>Describes whether the supplied semantic ranking was accepted for fusion.</summary>
/// <remarks>These values describe only caller-supplied ranking-list metadata, not index recall, model execution, or current authorization.</remarks>
public enum SemanticRankingStatus
{
    /// <summary>No semantic ranking was supplied; the filtered FTS order is returned.</summary>
    FullTextOnly,
    /// <summary>A complete ranking list matching the supplied workspace and model context was accepted.</summary>
    AcceptedComplete,
    /// <summary>The supplied ranking list was marked incomplete and was rejected.</summary>
    RejectedIncomplete,
    /// <summary>The supplied ranking list did not match the supplied workspace or model context.</summary>
    RejectedIncompatible,
    /// <summary>The supplied ranking list exceeded the maximum input size and was rejected.</summary>
    RejectedTooManyCandidates,
    /// <summary>The supplied ranking list had no candidate collection and was rejected.</summary>
    RejectedInvalidCandidates,
    /// <summary>Execution was cancelled; no hits were published.</summary>
    Cancelled
}

/// <summary>Atomic result of the pure rank combination operation.</summary>
public sealed record HybridSearchFusionResult(bool IsCancelled, IReadOnlyList<HybridSearchHit> Hits,
    SemanticRankingStatus SemanticRankingStatus);

/// <summary>
/// Deterministically combines caller-provided FTS order with an optional, complete, context-matched semantic order.
/// This is a ranking algorithm only: it does not query a model or index, prove recall/latency, read grants, or make
/// the host scope authoritative. Callers must pass their existing authorized scope and positive expected revisions.
/// </summary>
/// <remarks>
/// Uses reciprocal rank fusion with fixed k=60 and one-based ranks: sum(1 / (60 + rank)). Raw scores are never
/// compared. Ties use FTS rank, semantic rank, then ordinal workspace/source/path/revision. Duplicate identities
/// count once per list at their first position. A missing or rejected semantic list leaves the filtered FTS hits in
/// their input order, and the result reports that list decision. AcceptedComplete means only that caller metadata
/// passed these checks; it does not prove index completeness, model execution, recall, or current grants. Cancellation returns no hits. This operation is not a session transaction
/// and does not provide a current-grant readback guarantee.
/// </remarks>
public sealed class HybridSearchFusion
{
    /// <summary>The fixed reciprocal-rank-fusion offset.</summary>
    public const int ReciprocalRankOffset = 60;
    /// <summary>Maximum number of input candidates accepted from either bounded ranking list.</summary>
    public const int MaximumInputCandidates = 100;

    /// <summary>Combines bounded rankings using only the explicitly supplied scope and revision expectations.</summary>
    /// <param name="context">Explicit host-selected workspace, allowed sources, model context, and expected revisions.</param>
    /// <param name="fullTextHits">The existing bounded FTS order.</param>
    /// <param name="semantic">Optional bounded semantic ranking; null means FTS-only.</param>
    /// <param name="limit">Maximum number of returned hits, from 1 through 100.</param>
    /// <param name="cancellationToken">Cancellation prevents publication of any result.</param>
    public HybridSearchFusionResult Execute(HybridSearchContext context, IReadOnlyList<SearchHit> fullTextHits,
        SemanticRankList? semantic, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(fullTextHits);
        ArgumentNullException.ThrowIfNull(context.AuthorizedSourceIds);
        ArgumentNullException.ThrowIfNull(context.ExpectedSemanticDocuments);
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        if (string.IsNullOrWhiteSpace(context.WorkspaceId) || string.IsNullOrWhiteSpace(context.ModelId) ||
            string.IsNullOrWhiteSpace(context.ModelRevision))
            throw new ArgumentException("Explicit workspace and model context are required.", nameof(context));
        if (cancellationToken.IsCancellationRequested) return CancelledResult();

        var (semanticStatus, semanticSnapshot) = CaptureSemanticSnapshot(context, semantic, cancellationToken);
        if (semanticStatus == SemanticRankingStatus.Cancelled) return CancelledResult();

        var allowedSources = context.AuthorizedSourceIds.ToHashSet(StringComparer.Ordinal);
        var expectedSemanticDocuments = context.ExpectedSemanticDocuments.ToHashSet();
        var fullTextSnapshot = fullTextHits.Take(MaximumInputCandidates).ToArray();
        var entries = new Dictionary<SearchDocumentKey, Accumulator>();
        var fullTextRank = 0;
        foreach (var hit in fullTextSnapshot)
        {
            if (cancellationToken.IsCancellationRequested) return CancelledResult();
            if (hit is null) continue;
            var key = KeyOf(hit);
            if (!IsInScope(key, context, allowedSources)) continue;
            if (entries.TryGetValue(key, out var existing) && existing.FullTextRank is not null) continue;
            fullTextRank++;
            if (!entries.TryGetValue(key, out var entry)) entries.Add(key, entry = new Accumulator(hit));
            entry.FullTextRank = fullTextRank;
            entry.FullTextHit = hit;
        }

        var compatibleSemantic = semanticStatus == SemanticRankingStatus.AcceptedComplete;

        if (compatibleSemantic)
        {
            var semanticRank = 0;
            var seenSemantic = new HashSet<SearchDocumentKey>();
            foreach (var candidate in semanticSnapshot!)
            {
                if (cancellationToken.IsCancellationRequested) return CancelledResult();
                if (candidate is null) continue;
                var key = candidate.Document;
                if (key is null) continue;
                if (!IsEligibleSemantic(key, context, allowedSources, expectedSemanticDocuments)) continue;
                if (!seenSemantic.Add(key)) continue;
                semanticRank++;
                if (!entries.TryGetValue(key, out var entry))
                    entries.Add(key, entry = new Accumulator(new SearchHit(key.WorkspaceId, key.SourceId,
                        key.RelativePath, key.Revision, candidate.Snippet ?? string.Empty)));
                if (entry.SemanticRank is null)
                {
                    entry.SemanticRank = semanticRank;
                    if (entry.FullTextRank is null)
                        entry.SemanticHit = new SearchHit(key.WorkspaceId, key.SourceId, key.RelativePath,
                            key.Revision, candidate.Snippet ?? string.Empty);
                }
            }
        }

        if (cancellationToken.IsCancellationRequested) return CancelledResult();
        if (!compatibleSemantic)
        {
            var fallback = entries.Values.Where(entry => entry.FullTextRank is not null)
                .OrderBy(entry => entry.FullTextRank)
                .Take(limit)
                .Select(entry => new HybridSearchHit(entry.FullTextHit!, SearchEvidenceSource.FullText,
                    1d / (ReciprocalRankOffset + entry.FullTextRank!.Value)))
                .ToArray();
            return cancellationToken.IsCancellationRequested
                ? CancelledResult()
                : new(false, Array.AsReadOnly(fallback), semanticStatus);
        }

        var ranked = entries.Values.Where(entry => entry.FullTextRank is not null || entry.SemanticRank is not null)
            .Select(entry => new
            {
                Entry = entry,
                Score = (entry.FullTextRank is int fr ? 1d / (ReciprocalRankOffset + fr) : 0d) +
                    (entry.SemanticRank is int sr ? 1d / (ReciprocalRankOffset + sr) : 0d)
            })
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Entry.FullTextRank ?? int.MaxValue)
            .ThenBy(item => item.Entry.SemanticRank ?? int.MaxValue)
            .ThenBy(item => item.Entry.Hit.WorkspaceId, StringComparer.Ordinal)
            .ThenBy(item => item.Entry.Hit.SourceId, StringComparer.Ordinal)
            .ThenBy(item => item.Entry.Hit.RelativePath, StringComparer.Ordinal)
            .ThenBy(item => item.Entry.Hit.Revision, StringComparer.Ordinal)
            .Take(limit)
            .Select(item => new HybridSearchHit(item.Entry.FullTextHit ?? item.Entry.SemanticHit!,
                item.Entry.FullTextRank is not null
                    ? item.Entry.SemanticRank is not null ? SearchEvidenceSource.FullTextAndSemantic : SearchEvidenceSource.FullText
                    : SearchEvidenceSource.Semantic,
                item.Score))
            .ToArray();

        return cancellationToken.IsCancellationRequested
            ? CancelledResult()
            : new(false, Array.AsReadOnly(ranked), semanticStatus);
    }

    private static (SemanticRankingStatus Status, SemanticRankCandidate[]? Candidates) CaptureSemanticSnapshot(
        HybridSearchContext context, SemanticRankList? semantic, CancellationToken cancellationToken)
    {
        if (semantic is null) return (SemanticRankingStatus.FullTextOnly, null);
        if (!semantic.IsComplete) return (SemanticRankingStatus.RejectedIncomplete, null);
        if (!string.Equals(semantic.WorkspaceId, context.WorkspaceId, StringComparison.Ordinal) ||
            !string.Equals(semantic.ModelId, context.ModelId, StringComparison.Ordinal) ||
            !string.Equals(semantic.ModelRevision, context.ModelRevision, StringComparison.Ordinal))
            return (SemanticRankingStatus.RejectedIncompatible, null);
        if (semantic.Candidates is null) return (SemanticRankingStatus.RejectedInvalidCandidates, null);

        var snapshot = new List<SemanticRankCandidate>(MaximumInputCandidates);
        using var enumerator = semantic.Candidates.GetEnumerator();
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return (SemanticRankingStatus.Cancelled, null);
            var hasCandidate = enumerator.MoveNext();
            if (cancellationToken.IsCancellationRequested) return (SemanticRankingStatus.Cancelled, null);
            if (!hasCandidate) break;
            if (snapshot.Count == MaximumInputCandidates)
                return (SemanticRankingStatus.RejectedTooManyCandidates, null);

            var candidate = enumerator.Current;
            if (cancellationToken.IsCancellationRequested) return (SemanticRankingStatus.Cancelled, null);
            snapshot.Add(candidate);
        }

        return (SemanticRankingStatus.AcceptedComplete, snapshot.ToArray());
    }

    private static HybridSearchFusionResult CancelledResult() =>
        new(true, Array.Empty<HybridSearchHit>(), SemanticRankingStatus.Cancelled);

    private static SearchDocumentKey KeyOf(SearchHit hit) => new(hit.WorkspaceId, hit.SourceId, hit.RelativePath, hit.Revision);

    private static bool IsInScope(SearchDocumentKey key, HybridSearchContext context, IReadOnlySet<string> allowedSources) =>
        key is not null &&
        string.Equals(key.WorkspaceId, context.WorkspaceId, StringComparison.Ordinal) &&
        allowedSources.Contains(key.SourceId) &&
        !string.IsNullOrWhiteSpace(key.RelativePath) && !string.IsNullOrWhiteSpace(key.Revision);

    private static bool IsEligibleSemantic(SearchDocumentKey key, HybridSearchContext context,
        IReadOnlySet<string> allowedSources, IReadOnlySet<SearchDocumentKey> expectedSemanticDocuments) =>
        IsInScope(key, context, allowedSources) && !string.IsNullOrWhiteSpace(key.Revision) &&
        expectedSemanticDocuments.Contains(key);

    private sealed class Accumulator(SearchHit hit)
    {
        public SearchHit Hit { get; } = hit;
        public SearchHit? FullTextHit { get; set; }
        public SearchHit? SemanticHit { get; set; }
        public int? FullTextRank { get; set; }
        public int? SemanticRank { get; set; }
    }
}
