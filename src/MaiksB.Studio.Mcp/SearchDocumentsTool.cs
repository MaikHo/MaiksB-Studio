using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Search;
using ModelContextProtocol.Protocol;

namespace MaiksB.Studio.Mcp;

/// <summary>Exposes the core read-only search use case through one bounded presentation adapter.</summary>
public sealed class SearchDocumentsTool
{
    /// <summary>Ceiling for the UTF-8 JSON text payload returned as MCP text content.</summary>
    public const int MaximumPayloadUtf8Bytes = 32 * 1024;

    /// <summary>Cooperative cancellation budget for one search request.</summary>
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

    /// <summary>Executes the bound Core use case for explicit non-wire test fixtures.</summary>
    /// <param name="query">A bounded literal search query.</param>
    /// <param name="limit">Maximum number of results.</param>
    /// <param name="cancellationToken">Cooperative cancellation token.</param>
    /// <returns>A success payload or a safe MCP error.</returns>
    public async Task<CallToolResult> SearchDocumentsAsync(string query, int limit,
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
            return ToolError("Search could not be completed safely.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (outcome is SearchCancelled)
        {
            return ToolError("Search did not complete within its cooperative time limit.");
        }

        if (outcome is not SearchSucceeded succeeded)
        {
            return ToolError("Search query or adapter response was rejected.");
        }

        var projected = new List<PresentedHit>(succeeded.Hits.Count);
        foreach (var hit in succeeded.Hits)
        {
            if (!IsWellFormedUtf16(hit.RelativePath) || !IsSafeRelativePath(hit.RelativePath) ||
                !IsWellFormedUtf16(hit.Revision) || !IsSafeRevision(hit.Revision))
            {
                return ToolError("Search query or adapter response was rejected.");
            }

            projected.Add(new(hit.RelativePath, hit.Revision));
        }

        var json = JsonSerializer.Serialize(projected, s_jsonOptions);
        return Encoding.UTF8.GetByteCount(json) <= MaximumPayloadUtf8Bytes
            ? ToolSuccess(json)
            : ToolError("Search result exceeded the UTF-8 payload limit.");
    }

    private static CallToolResult ToolSuccess(string text)
        => new() { Content = [new TextContentBlock { Text = text }], IsError = false };

    internal static CallToolResult ToolError(string safeMessage)
        => new() { Content = [new TextContentBlock { Text = safeMessage }], IsError = true };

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

    private static bool IsWellFormedUtf16(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (char.IsHighSurrogate(value[index]))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1])) return false;
                index++;
            }
            else if (char.IsLowSurrogate(value[index]))
            {
                return false;
            }
        }

        return true;
    }

    private sealed record PresentedHit(string RelativePath, string Revision);
}
