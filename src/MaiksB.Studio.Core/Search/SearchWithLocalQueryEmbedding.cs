using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Search;

/// <summary>Explicit local query transfer followed by read-only cached hybrid ranking.
/// Does not embed documents, persist queries, or confer opening authority.</summary>
public sealed class SearchWithLocalQueryEmbedding(LocalEmbeddingProbe probe, SearchCachedHybridDocuments hybrid)
{
    /// <summary>Validates the captured scope before sending the literal query, then revalidates through the hybrid use case.
    /// Expected provider failures preserve the independent FTS path.</summary>
    public async Task<CachedHybridSearchResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        string query, IReadOnlyCollection<SourceGrant> scope, string model, string revision, int dimensions,
        int limit, CancellationToken token)
    {
        static CachedHybridSearchResult Empty(CachedHybridSearchDisposition disposition) => new(disposition, null, false, []);
        bool Current() => ReferenceEquals(owner.Session, session) && !owner.IsDisposed &&
            owner is IWorkspaceRetirementState { IsRetired: false };
        if (token.IsCancellationRequested) return Empty(CachedHybridSearchDisposition.Cancelled);
        var selected = scope.ToArray();
        if (!Current() || selected.Length is 0 or > RankCachedSemanticDocuments.MaximumSources ||
            selected.Any(g => !g.IsEnabled) || selected.GroupBy(g => g.SourceId, StringComparer.Ordinal).Any(g => g.Count() != 1) ||
            !EmbeddingCacheKey.IsValidProfile(model, revision, dimensions))
            return Empty(CachedHybridSearchDisposition.Unavailable);
        try
        {
            SearchQueryRules.ValidateQuery(query);
            SearchQueryRules.ValidateLimit(limit);
            var grants = await session.ReadSourceGrantsAsync(session.Id, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!Current() || selected.Any(g => grants.Count(f => f.SourceId == g.SourceId) != 1 || !grants.Contains(g)))
                return Empty(CachedHybridSearchDisposition.Unavailable);
            SemanticQueryVectorProfile? vector = null;
            try
            {
                var response = await probe.ExecuteAsync(model, [query], cancellationToken: token).ConfigureAwait(false);
                if (response.Dimensions == dimensions && response.Vectors[0].Any(v => v != 0f))
                    vector = new(session.Id, model, revision, dimensions, response.Vectors[0]);
            }
            catch (EmbeddingProviderException) { /* Ordinary FTS fallback; never try another provider. */ }
            token.ThrowIfCancellationRequested();
            if (!Current()) return Empty(CachedHybridSearchDisposition.Unavailable);
            return await hybrid.ExecuteAsync(session, owner, query, vector, selected, limit, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Empty(CachedHybridSearchDisposition.Cancelled); }
        catch (WorkspacePersistenceException) { return Empty(CachedHybridSearchDisposition.Unavailable); }
        catch (WorkspaceOwnerRetiredException) { return Empty(CachedHybridSearchDisposition.Unavailable); }
        catch (ArgumentException) { return Empty(CachedHybridSearchDisposition.Unavailable); }
    }
}
