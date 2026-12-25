using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Search;

/// <summary>Outcome of the explicit cache-assisted FTS workflow.</summary>
public enum CachedHybridSearchDisposition
{
    /// <summary>Search completed, including an empty result or fallback to FTS.</summary>
    Succeeded,
    /// <summary>No partial results are returned on cancellation.</summary>
    Cancelled,
    /// <summary>Workspace or scope became invalid, or the ordinary FTS path failed.</summary>
    Unavailable
}

/// <summary>Ranked hits and cache-only metadata, not a measure of whole-source semantic coverage.</summary>
public sealed record CachedHybridSearchResult(CachedHybridSearchDisposition Disposition,
    CachedSemanticRankingResult? CacheRanking, bool UsedSemanticCache, IReadOnlyList<HybridSearchHit> Hits);

/// <summary>Explicit, UI-independent FTS and optional cache-based semantic rank combination.
/// No query embedding/provider calls occur here; the query vector must be provided explicitly.
/// A missing, rejected or incomplete cache snapshot preserves FTS; an accepted cache ranking
/// describes only cached documents, never the source corpus. No result authorizes a later open.</summary>
public sealed class SearchCachedHybridDocuments(SearchDocuments fullText, RankCachedSemanticDocuments cached)
{
    /// <summary>Executes FTS with the existing literal query rules and combines the current cached model ranking.</summary>
    public async Task<CachedHybridSearchResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        string literalQuery, SemanticQueryVectorProfile? queryVector, IReadOnlyCollection<SourceGrant> scope,
        int limit, CancellationToken token = default, double? minimumCosineSimilarity = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(scope);
        if (token.IsCancellationRequested) return Empty(CachedHybridSearchDisposition.Cancelled);
        // No default threshold: it must be calibrated for the explicit model/profile by the caller.
        if (minimumCosineSimilarity is { } cutoff && (!double.IsFinite(cutoff) || cutoff is < -1 or > 1))
            return Empty(CachedHybridSearchDisposition.Unavailable);
        bool Current() => ReferenceEquals(session, owner.Session) && owner is IWorkspaceRetirementState { IsRetired: false } &&
            !owner.IsDisposed;
        if (!Current()) return Empty(CachedHybridSearchDisposition.Unavailable);
        var selected = scope.ToArray();
        if (selected.Any(g => g is null || !g.IsEnabled) || selected.GroupBy(g => g.SourceId, StringComparer.Ordinal).Any(g => g.Count() != 1))
            return Empty(CachedHybridSearchDisposition.Unavailable);
        var ids = selected.Select(g => g.SourceId).ToArray();
        async Task<bool> IsCurrentScope()
        {
            if (!Current()) return false;
            var grants = await session.ReadSourceGrantsAsync(session.Id, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return Current() && selected.All(g => grants.Count(f => f.SourceId == g.SourceId) == 1 && grants.Contains(g));
        }

        try
        {
            if (!await IsCurrentScope().ConfigureAwait(false)) return Empty(CachedHybridSearchDisposition.Unavailable);
            SearchQueryRules.ValidateLimit(limit);
            var baseline = await fullText.ExecuteAsync(session, session.Id, literalQuery,
                SearchQueryRules.MaximumResultLimit, ids, token).ConfigureAwait(false);
            if (baseline is SearchCancelled || token.IsCancellationRequested) return Empty(CachedHybridSearchDisposition.Cancelled);
            if (baseline is not SearchSucceeded fts) return Empty(CachedHybridSearchDisposition.Unavailable);
            CachedSemanticRankingResult? ranking = null;
            if (queryVector is not null)
            {
                if (queryVector.WorkspaceId != session.Id) return Empty(CachedHybridSearchDisposition.Unavailable);
                try
                {
                    ranking = await cached.ExecuteAsync(session, owner, queryVector, selected,
                        RankTransientSemanticDocuments.MaximumCandidates, token, minimumCosineSimilarity).ConfigureAwait(false);
                }
                catch (ArgumentException) { ranking = new(CachedSemanticRankingDisposition.CacheUnavailable, 0, 0, []); }
                if (ranking.Disposition == CachedSemanticRankingDisposition.Cancelled || token.IsCancellationRequested)
                    return Empty(CachedHybridSearchDisposition.Cancelled);
                if (ranking.Disposition == CachedSemanticRankingDisposition.NotAuthorized)
                    return Empty(CachedHybridSearchDisposition.Unavailable);
            }
            if (!await IsCurrentScope().ConfigureAwait(false)) return Empty(CachedHybridSearchDisposition.Unavailable);
            // Complete here means the cache candidate ranking was accepted, not that every source document has vectors.
            if (ranking is not { Disposition: CachedSemanticRankingDisposition.Ranked, RejectedCandidates: 0 } ||
                ranking.Hits.Count == 0 || queryVector is null)
            {
                var fallback = Array.AsReadOnly(fts.Hits.Take(limit).Select((hit, rank) =>
                    new HybridSearchHit(hit, SearchEvidenceSource.FullText,
                        1d / (HybridSearchFusion.ReciprocalRankOffset + rank + 1))).ToArray());
                if (token.IsCancellationRequested) return Empty(CachedHybridSearchDisposition.Cancelled);
                return Current() ? new(CachedHybridSearchDisposition.Succeeded, ranking, false, fallback)
                    : Empty(CachedHybridSearchDisposition.Unavailable);
            }

            var candidates = ranking.Hits.Select(r => new SemanticRankCandidate(new(r.Identity.WorkspaceId,
                r.Identity.SourceId, r.Identity.RelativePath, r.Identity.Revision), string.Empty)).ToArray();
            var expected = candidates.Select(c => c.Document).ToHashSet();
            var fused = new HybridSearchFusion().Execute(new(session.Id, ids, queryVector.ModelId, queryVector.ModelRevision, expected),
                fts.Hits, new(session.Id, queryVector.ModelId, queryVector.ModelRevision, true, candidates), limit, token);
            if (fused.IsCancelled || token.IsCancellationRequested) return Empty(CachedHybridSearchDisposition.Cancelled);
            return Current() ? new(CachedHybridSearchDisposition.Succeeded, ranking,
                fused.SemanticRankingStatus == SemanticRankingStatus.AcceptedComplete, fused.Hits)
                : Empty(CachedHybridSearchDisposition.Unavailable);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Empty(CachedHybridSearchDisposition.Cancelled); }
        catch (WorkspacePersistenceException) { return Empty(CachedHybridSearchDisposition.Unavailable); }
        catch (WorkspaceOwnerRetiredException) { return Empty(CachedHybridSearchDisposition.Unavailable); }
        catch (ArgumentException) { return Empty(CachedHybridSearchDisposition.Unavailable); }
    }

    private static CachedHybridSearchResult Empty(CachedHybridSearchDisposition disposition) => new(disposition, null, false, []);
}
