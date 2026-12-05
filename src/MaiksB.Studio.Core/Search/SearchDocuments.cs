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
public sealed record SearchSucceeded(IReadOnlyList<SearchHit> Hits) : SearchOutcome;

/// <summary>Search was cancelled by its caller.</summary>
public sealed record SearchCancelled : SearchOutcome;

/// <summary>Search could not safely complete for an expected invalid or unavailable request.</summary>
public sealed record SearchFailed : SearchOutcome;

/// <summary>Workspace-bound search adapter contract; every scope is explicit and non-null.</summary>
public interface ISearchIndex
{
    /// <summary>Returns the currently active source grants in the named workspace.</summary>
    Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken);

    /// <summary>Returns bounded results for exactly the explicit source scope.</summary>
    Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken);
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
    /// <returns>A typed success, cancellation, or safe expected failure.</returns>
    public async Task<SearchOutcome> ExecuteAsync(ISearchIndex index, string workspaceId, string query, int limit,
        IReadOnlyCollection<string> authorizedSourceScope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var authorized = authorizedSourceScope.ToHashSet(StringComparer.Ordinal);
            if (authorized.Count == 0) return new SearchSucceeded(Array.Empty<SearchHit>());

            var active = await index.GetEnabledSourceIdsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            var scope = active.Where(authorized.Contains).ToHashSet(StringComparer.Ordinal);
            if (scope.Count == 0) return new SearchSucceeded(Array.Empty<SearchHit>());

            var hits = await index.SearchAsync(workspaceId, query, limit, scope, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (hits.Any(hit => !string.Equals(hit.WorkspaceId, workspaceId, StringComparison.Ordinal) || !scope.Contains(hit.SourceId)))
                return new SearchFailed();
            return new SearchSucceeded(hits);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SearchCancelled();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new SearchFailed();
        }
    }
}
