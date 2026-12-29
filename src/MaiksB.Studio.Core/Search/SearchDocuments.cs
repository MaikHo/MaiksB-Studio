namespace MaiksB.Studio.Core.Search;

/// <summary>A revision-bound search result safe to pass to a presentation host.</summary>
/// <param name="WorkspaceId">Opaque workspace identity.</param>
/// <param name="SourceId">Opaque source grant identity.</param>
/// <param name="RelativePath">Path relative to the explicitly granted source.</param>
/// <param name="Revision">Content revision used to validate opening the result.</param>
/// <param name="Snippet">Bounded inert text excerpt.</param>
public sealed record SearchHit(string WorkspaceId, string SourceId, string RelativePath, string Revision, string Snippet);

/// <summary>Typed result of the UI-independent read-only search workflow.</summary>
public abstract record SearchOutcome;

/// <summary>Search completed, including when no documents matched.</summary>
/// <param name="Hits">The bounded revision-bound results, possibly empty.</param>
public sealed record SearchSucceeded(IReadOnlyList<SearchHit> Hits) : SearchOutcome;

/// <summary>Search was cancelled by its caller.</summary>
public sealed record SearchCancelled : SearchOutcome;

/// <summary>Search could not safely complete for an expected invalid or unavailable request.</summary>
public sealed record SearchFailed : SearchOutcome;

/// <summary>The workspace-bound search adapter does not match the workspace selected by the host.</summary>
public sealed class SearchWorkspaceMismatchException : Exception
{
    /// <summary>Creates the explicit workspace binding rejection.</summary>
    public SearchWorkspaceMismatchException() : base("Search adapter workspace binding mismatch.") { }
}

/// <summary>Identity of one currently enabled source grant at a single authority read.</summary>
/// <param name="SourceId">Opaque source identity, not a local path.</param>
/// <param name="Generation">Monotonic authority generation; reactivation creates a new generation.</param>
public sealed record SearchGrantVersion(string SourceId, long Generation);

/// <summary>Workspace-bound search adapter contract; every scope is explicit and non-null.</summary>
public interface ISearchIndex
{
    /// <summary>Returns the currently active source grants in the named workspace.</summary>
    /// <param name="workspaceId">The explicit identity of the workspace bound to this adapter.</param>
    /// <param name="cancellationToken">Cancels the grant read.</param>
    /// <returns>The source IDs enabled at this read point.</returns>
    Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken);

    /// <summary>Returns the current enabled source identities and their authority generations from one read.
    /// A synthetic immutable index may use a fixed generation; a mutable authority must return its actual generation.</summary>
    Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId,
        CancellationToken cancellationToken);

    /// <summary>Returns bounded results for exactly the explicit source scope.</summary>
    /// <param name="workspaceId">The explicit identity of the workspace bound to this adapter.</param>
    /// <param name="query">The validated literal query.</param>
    /// <param name="limit">The validated maximum number of results.</param>
    /// <param name="sourceScope">The non-null, authorized source IDs; empty never means all sources.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Revision-bound hits from the selected workspace and scope.</returns>
    Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken);
}

/// <summary>Metadata-only search using a corpus restricted to the explicit active scope.</summary>
/// <remarks>The final scope is an all-or-nothing ranking dependency, not just a hit filter.</remarks>
public interface IScopeIsolatedSearchIndex : ISearchIndex { }

/// <summary>The complete authorized ranking corpus could not be established.</summary>
public sealed class SearchScopeUnavailableException : Exception
{
    /// <summary>Creates a safe failure without source paths or corpus contents.</summary>
    public SearchScopeUnavailableException() : base("Scoped search could not safely complete.") { }
}

/// <summary>Coordinates workspace authorization and a bounded search through a workspace-bound index adapter.</summary>
public sealed class SearchDocuments
{
    /// <summary>Intersects the host-authorized scope with active grants and rejects adapter results outside it.</summary>
    /// <param name="index">The adapter already bound to the selected workspace.</param>
    /// <param name="workspaceId">The explicitly selected workspace identity.</param>
    /// <param name="query">The literal search expression.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="authorizedSourceScope">Source IDs authorized by the host workflow. An empty scope returns no results.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>A typed success, cancellation, or safe expected failure. Unexpected adapter/runtime failures propagate.</returns>
    public async Task<SearchOutcome> ExecuteAsync(ISearchIndex index, string workspaceId, string query, int limit,
        IReadOnlyCollection<string> authorizedSourceScope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                SearchQueryRules.ValidateQuery(query);
                SearchQueryRules.ValidateLimit(limit);
            }
            catch (ArgumentException)
            {
                return new SearchFailed();
            }

            // Keep the authorization decision private; neither a mutable caller collection nor the adapter
            // receives this set or can change the scope later used to validate its answer.
            var authorized = authorizedSourceScope.ToHashSet(StringComparer.Ordinal);
            if (authorized.Count == 0) return new SearchSucceeded(Array.Empty<SearchHit>());

            var active = await index.GetEnabledSearchGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TrySnapshot(active, out var initial)) return new SearchFailed();
            var scope = initial.Keys.Where(authorized.Contains).ToHashSet(StringComparer.Ordinal);
            if (scope.Count == 0) return new SearchSucceeded(Array.Empty<SearchHit>());

            var adapterScope = Array.AsReadOnly(scope.ToArray());
            var adapterHits = await index.SearchAsync(workspaceId, query, limit, adapterScope, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var hits = adapterHits.ToArray();
            if (hits.Any(hit => !string.Equals(hit.WorkspaceId, workspaceId, StringComparison.Ordinal) || !scope.Contains(hit.SourceId)))
                return new SearchFailed();

            var activeAfterSearch = await index.GetEnabledSearchGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TrySnapshot(activeAfterSearch, out var current)) return new SearchFailed();
            // Every allowed document may affect ranking even if its own hit is not returned.
            if (index is IScopeIsolatedSearchIndex && scope.Any(id =>
                !current.TryGetValue(id, out var version) || version != initial[id])) return new SearchFailed();
            // The same source ID after revocation/re-grant is not the same authority.
            var revalidatedHits = hits.Where(hit => scope.Contains(hit.SourceId) &&
                current.TryGetValue(hit.SourceId, out var generation) && generation == initial[hit.SourceId])
                .Take(limit).ToArray();
            return new SearchSucceeded(revalidatedHits);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SearchCancelled();
        }
        catch (Exception error) when (error is SearchWorkspaceMismatchException or SearchScopeUnavailableException)
        {
            return new SearchFailed();
        }
    }

    private static bool TrySnapshot(IReadOnlyCollection<SearchGrantVersion> grants,
        out Dictionary<string, long> snapshot)
    {
        snapshot = new(StringComparer.Ordinal);
        if (grants is null) return false;
        foreach (var grant in grants)
        {
            if (grant is null || string.IsNullOrWhiteSpace(grant.SourceId) || grant.Generation < 0 ||
                !snapshot.TryAdd(grant.SourceId, grant.Generation)) return false;
        }
        return true;
    }
}
