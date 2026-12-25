using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Search;

/// <summary>Outcome of ranking only previously cached document vectors, not corpus coverage.</summary>
public enum CachedSemanticRankingDisposition
{
    /// <summary>The bounded eligible cache snapshot was ranked; an empty cache is valid.</summary>
    Ranked,
    /// <summary>Cancellation discarded all results.</summary>
    Cancelled,
    /// <summary>The explicit scope or live workspace owner could not be verified.</summary>
    NotAuthorized,
    /// <summary>The cache role, a consistent snapshot or current document validation was unavailable.</summary>
    CacheUnavailable,
    /// <summary>The bounded scope or candidate count was exceeded; no partial ranking.</summary>
    InputLimitExceeded
}

/// <summary>Cache-only semantic evidence. This does not claim that every granted document was embedded.</summary>
public sealed record CachedSemanticRankingResult(CachedSemanticRankingDisposition Disposition,
    int CachedCandidates, int RejectedCandidates, IReadOnlyList<TransientSemanticDocumentRank> Hits)
{
    /// <summary>Valid ranked candidates excluded by an explicitly supplied similarity cutoff, not integrity failures.</summary>
    public int FilteredBySimilarity { get; init; }
}

/// <summary>Ranks an explicit model's persisted derived vectors, without embedding a document or invoking a provider.
/// Current grants, exact revisions and offsets are verified before using cached vectors. The returned identities
/// still need the existing open-hit check before navigation. The final cross-source checks are not atomic.</summary>
public sealed class RankCachedSemanticDocuments(OpenSearchHit opener)
{
    /// <summary>Bounds per-request grant enumeration independently of the FTS path.</summary>
    public const int MaximumSources = 100;

    /// <summary>Reads only the explicit scope and selected model provenance; no corpus-completeness claim.</summary>
    public async Task<CachedSemanticRankingResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        SemanticQueryVectorProfile query, IReadOnlyCollection<SourceGrant> scope, int limit,
        CancellationToken token = default, double? minimumCosineSimilarity = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(scope);
        if (limit is < 1 or > RankTransientSemanticDocuments.MaximumCandidates)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (minimumCosineSimilarity is { } cutoff && (!double.IsFinite(cutoff) || cutoff is < -1 or > 1))
            throw new ArgumentOutOfRangeException(nameof(minimumCosineSimilarity));
        bool Current() => ReferenceEquals(session, owner.Session) && session.Id == query.WorkspaceId &&
            owner is IWorkspaceRetirementState { IsRetired: false } && !owner.IsDisposed;
        if (token.IsCancellationRequested) return Empty(CachedSemanticRankingDisposition.Cancelled);
        if (!Current()) return Empty(CachedSemanticRankingDisposition.NotAuthorized);
        if (session is not IWorkspaceEmbeddingCacheStore cache) return Empty(CachedSemanticRankingDisposition.CacheUnavailable);
        var grants = scope.Take(MaximumSources + 1).ToArray();
        if (grants.Length > MaximumSources) return Empty(CachedSemanticRankingDisposition.InputLimitExceeded);
        if (grants.Any(g => g is null || !g.IsEnabled) ||
            grants.GroupBy(g => g.SourceId, StringComparer.Ordinal).Any(g => g.Count() != 1))
            return Empty(CachedSemanticRankingDisposition.NotAuthorized);
        // Snapshot the query before awaiting storage; the existing ranker validates norm and dimensions.
        if (query.Vector is null || !EmbeddingCacheKey.IsValidProfile(query.ModelId, query.ModelRevision, query.Dimensions) ||
            query.Vector.Count != query.Dimensions)
            throw new ArgumentException("An exact bounded query vector is required.", nameof(query));
        var stableQuery = query with { Vector = Array.AsReadOnly(query.Vector.Take(query.Dimensions + 1).ToArray()) };
        if (stableQuery.Vector.Count != query.Dimensions || stableQuery.Vector.Any(v => !float.IsFinite(v)) ||
            !stableQuery.Vector.Any(v => v != 0f))
            throw new ArgumentException("An exact nonzero finite query vector is required.", nameof(query));
        var entries = new List<EmbeddingCacheEntry>();
        try
        {
            foreach (var grant in grants.OrderBy(g => g.SourceId, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (!Current()) return Empty(CachedSemanticRankingDisposition.NotAuthorized);
                var snapshot = await cache.ListEmbeddingsAsync(session.Id, grant, query.ModelId, query.ModelRevision,
                    query.Dimensions, token).ConfigureAwait(false);
                if (snapshot is null) return Empty(CachedSemanticRankingDisposition.CacheUnavailable);
                foreach (var entry in snapshot)
                {
                    token.ThrowIfCancellationRequested();
                    if (entries.Count == RankTransientSemanticDocuments.MaximumCandidates)
                        return Empty(CachedSemanticRankingDisposition.InputLimitExceeded);
                    if (entry is null || entry.Key is null || entry.Key.WorkspaceId != session.Id ||
                        !entry.Key.Matches(grant) || entry.Key.ModelId != query.ModelId ||
                        entry.Key.ModelRevision != query.ModelRevision || entry.Key.Dimensions != query.Dimensions ||
                        !EmbeddingCacheEntry.TrySnapshot(entry.Key, entry.Segments, out var copy))
                        return Empty(CachedSemanticRankingDisposition.CacheUnavailable);
                    entries.Add(copy!);
                }
            }

            var candidates = new List<EmbeddedSearchHitResult>(entries.Count);
            var rejected = 0;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (!Current()) return Empty(CachedSemanticRankingDisposition.NotAuthorized);
                var key = entry.Key;
                var hit = new SearchHit(key.WorkspaceId, key.SourceId, key.RelativePath, key.Revision, string.Empty);
                var opened = await opener.ExecuteAsync(session, query.WorkspaceId, hit, grants, token).ConfigureAwait(false);
                if (opened.Disposition == OpenSearchHitDisposition.Cancelled) return Empty(CachedSemanticRankingDisposition.Cancelled);
                if (opened.Disposition == OpenSearchHitDisposition.NotAuthorized) return Empty(CachedSemanticRankingDisposition.NotAuthorized);
                if (opened.Disposition != OpenSearchHitDisposition.Opened || opened.OpenedDocumentIdentity is null ||
                    opened.Grant is null || !key.Matches(opened.Grant) || opened.Document is null ||
                    !EmbedSelectedSearchHitWithCache.MatchesDocument(entry, opened.Document.Content))
                {
                    rejected++;
                    continue;
                }
                candidates.Add(new(EmbedSelectedSearchHitDisposition.Embedded, opened.OpenedDocumentIdentity,
                    key.ModelId, key.ModelRevision, key.Dimensions, entry.Segments));
            }
            var result = await new RankTransientSemanticDocuments(opener).ExecuteAsync(session, owner, stableQuery,
                candidates, grants, RankTransientSemanticDocuments.MaximumCandidates, token).ConfigureAwait(false);
            if (result.IsCancelled || token.IsCancellationRequested) return Empty(CachedSemanticRankingDisposition.Cancelled);
            if (!Current() || result.Disposition is TransientSemanticRankingDisposition.NotAuthorized or
                TransientSemanticRankingDisposition.OwnerUnavailable) return Empty(CachedSemanticRankingDisposition.NotAuthorized);
            if (result.Disposition != TransientSemanticRankingDisposition.Ranked)
                return Empty(CachedSemanticRankingDisposition.CacheUnavailable);
            // Late grant changes across sources must not expose earlier matches. No new read authority is created.
            var finalGrants = await session.ReadSourceGrantsAsync(session.Id, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!Current() || grants.Any(g => finalGrants.Count(f => f.SourceId == g.SourceId) != 1 ||
                    !finalGrants.Contains(g)))
                return Empty(CachedSemanticRankingDisposition.NotAuthorized);
            // The transient ranker includes below-cutoff candidates in its rejection count.
            // Separate that caller-selected ranking policy from failed integrity checks here.
            var eligible = minimumCosineSimilarity is { } minimum
                ? result.Hits.Where(h => h.CosineSimilarity >= minimum).ToArray()
                : result.Hits.ToArray();
            if (token.IsCancellationRequested) return Empty(CachedSemanticRankingDisposition.Cancelled);
            if (!Current()) return Empty(CachedSemanticRankingDisposition.NotAuthorized);
            return new(CachedSemanticRankingDisposition.Ranked, entries.Count,
                rejected + result.RejectedCandidateCount, Array.AsReadOnly(eligible.Take(limit).ToArray()))
            {
                FilteredBySimilarity = result.Hits.Count - eligible.Length
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Empty(CachedSemanticRankingDisposition.Cancelled); }
        catch (WorkspaceOwnerRetiredException) { return Empty(CachedSemanticRankingDisposition.NotAuthorized); }
        catch (WorkspacePersistenceException) { return Empty(CachedSemanticRankingDisposition.CacheUnavailable); }
    }

    private static CachedSemanticRankingResult Empty(CachedSemanticRankingDisposition disposition) =>
        new(disposition, 0, 0, Array.Empty<TransientSemanticDocumentRank>());
}
