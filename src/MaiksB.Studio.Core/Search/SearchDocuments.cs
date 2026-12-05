namespace MaiksB.Studio.Core.Search;

/// <summary>A revision-bound search result safe to pass to a presentation host.</summary>
/// <param name="WorkspaceId">Opaque workspace identity.</param>
/// <param name="SourceId">Opaque source grant identity.</param>
/// <param name="RelativePath">Path relative to the explicitly granted source.</param>
/// <param name="Revision">Content revision used to validate opening the result.</param>
/// <param name="Snippet">Bounded inert text excerpt.</param>
public sealed record SearchHit(string WorkspaceId, string SourceId, string RelativePath, string Revision, string Snippet);

/// <summary>SQLite-independent port for the bounded read-only search query.</summary>
public interface ISearchIndex
{
    /// <summary>Searches the current workspace within an explicit, pre-limited grant scope.</summary>
    /// <param name="query">One to eight literal terms.</param>
    /// <param name="limit">Maximum result count, from 1 through 50.</param>
    /// <param name="cancellationToken">Cancels before or during query execution.</param>
    /// <param name="sourceScope">Allowed opaque source IDs; null means all currently enabled sources.</param>
    /// <returns>Results from the requested scope; the adapter rechecks authoritative grants after the FTS query.</returns>
    Task<IReadOnlyList<SearchHit>> SearchAsync(string query, int limit = 20,
        CancellationToken cancellationToken = default, IReadOnlyCollection<string>? sourceScope = null);
}

/// <summary>Executes the shared read-only search use case through a workspace-specific index port.</summary>
public sealed class SearchDocuments
{
    /// <summary>Runs a bounded search without depending on UI or persistence types.</summary>
    /// <param name="index">The already opened workspace's search port.</param>
    /// <param name="query">The literal search expression.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="sourceScope">Source IDs authorized by the calling workflow.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>Revision-bound results. The caller must still validate current workspace and source epochs before presentation.</returns>
    public Task<IReadOnlyList<SearchHit>> ExecuteAsync(ISearchIndex index, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(sourceScope);
        return index.SearchAsync(query, limit, cancellationToken, sourceScope);
    }
}
