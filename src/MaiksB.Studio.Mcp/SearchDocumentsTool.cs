using System.ComponentModel;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Search;
using ModelContextProtocol.Server;

namespace MaiksB.Studio.Mcp;

/// <summary>Exposes the core read-only search use case through one bounded presentation adapter.</summary>
[McpServerToolType]
public sealed class SearchDocumentsTool
{
    /// <summary>Hard UTF-8 output ceiling for the JSON result payload.</summary>
    public const int MaximumResultBytes = 32 * 1024;

    /// <summary>Maximum duration of one read-only search request.</summary>
    public static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SearchDocuments _search;
    private readonly ISearchIndex _index;
    private readonly string _workspaceId;
    private readonly IReadOnlyList<string> _authorizedSourceIds;

    /// <summary>Creates the production research tool bound to its fixed synthetic workspace and one source.</summary>
    /// <param name="search">The shared UI-independent search use case.</param>
    /// <param name="index">The synthetic index bound to the same workspace.</param>
    public SearchDocumentsTool(SearchDocuments search, ISearchIndex index)
        : this(search, index, SyntheticSearchIndex.WorkspaceId, [SyntheticSearchIndex.AllowedSourceId])
    {
    }

    /// <summary>Creates a tool bound to an immutable host-selected workspace and source scope.</summary>
    /// <param name="search">The shared UI-independent search use case.</param>
    /// <param name="index">The adapter bound to the same workspace.</param>
    /// <param name="workspaceId">The host-selected workspace identity.</param>
    /// <param name="authorizedSourceIds">The host-selected source IDs.</param>
    public SearchDocumentsTool(SearchDocuments search, ISearchIndex index, string workspaceId,
        IReadOnlyCollection<string> authorizedSourceIds)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(authorizedSourceIds);
        _search = search;
        _index = index;
        _workspaceId = workspaceId;
        _authorizedSourceIds = Array.AsReadOnly(authorizedSourceIds.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Searches the fixed synthetic research workspace and returns relative paths and revisions only.</summary>
    /// <param name="query">One to eight literal word terms, up to 128 characters.</param>
    /// <param name="limit">Maximum number of results, from 1 through 50.</param>
    /// <param name="cancellationToken">Protocol cancellation for this request.</param>
    /// <returns>A bounded JSON array containing only relative paths and revisions, or a safe error object.</returns>
    [McpServerTool(Name = "search_documents"), Description("Search the fixed synthetic local research workspace. Accepts only a literal query and a result limit; paths and source scope cannot be selected. Returns relative locations and revisions only, never document text.")]
    public async Task<string> SearchDocumentsAsync(
        [Description("One to eight literal word terms, up to 128 characters.")] string query,
        [Description("Maximum result count from 1 to 50.")] int limit = 10,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SearchTimeout);

        SearchOutcome outcome;
        try
        {
            outcome = await _search.ExecuteAsync(_index, _workspaceId, query, limit,
                _authorizedSourceIds, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return SafeError("Search could not be completed safely.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (outcome is SearchCancelled)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return SafeError("Search timed out or was cancelled.");
        }

        if (outcome is not SearchSucceeded succeeded)
        {
            return SafeError("Search input or adapter response was rejected.");
        }

        var projected = new List<PresentedHit>(succeeded.Hits.Count);
        foreach (var hit in succeeded.Hits)
        {
            if (!IsSafeRelativePath(hit.RelativePath) || !IsSafeRevision(hit.Revision))
            {
                return SafeError("Search input or adapter response was rejected.");
            }

            projected.Add(new(hit.RelativePath, hit.Revision));
        }

        var json = JsonSerializer.Serialize(projected, s_jsonOptions);
        return Encoding.UTF8.GetByteCount(json) <= MaximumResultBytes
            ? json
            : SafeError("Search result exceeded the output limit.");
    }

    private static bool IsSafeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 512 || Encoding.UTF8.GetByteCount(path) > 1024 ||
            path.StartsWith('/') || path.Contains('\\') || path.Contains(':') ||
            Path.IsPathRooted(path) || path.Any(char.IsControl))
        {
            return false;
        }

        var segments = path.Split('/');
        return segments.All(segment => segment.Length > 0 && segment is not ("." or ".."));
    }

    private static bool IsSafeRevision(string revision)
        => !string.IsNullOrWhiteSpace(revision) && revision.Length <= 128 &&
           revision.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static string SafeError(string message) => JsonSerializer.Serialize(new { error = message }, s_jsonOptions);

    private sealed record PresentedHit(string RelativePath, string Revision);
}
