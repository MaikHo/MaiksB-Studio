using MaiksB.Studio.Core.Search;

namespace MaiksB.Studio.Mcp;

/// <summary>Immutable fake index with a same-named but unbound foreign source.</summary>
public sealed class SyntheticSearchIndex : ISearchIndex
{
    /// <summary>The fixed workspace identifier used only by the local research fixture.</summary>
    public const string WorkspaceId = "research-workspace";

    /// <summary>The one source ID bound into the tool's host-side authorization snapshot.</summary>
    public const string AllowedSourceId = "research-source-allowed";

    /// <summary>A same-named synthetic source deliberately outside the tool's bound source scope.</summary>
    public const string ForeignSourceId = "research-source-foreign";

    private static readonly SearchHit[] s_documents =
    [
        new(WorkspaceId, AllowedSourceId, "docs/overview.md", "revision-a1", "Synthetic authorized match."),
        new(WorkspaceId, ForeignSourceId, "docs/overview.md", "revision-b1", "Synthetic foreign match."),
    ];

    /// <inheritdoc />
    public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureWorkspace(workspaceId);
        IReadOnlyCollection<string> activeFixtureGrants = Array.AsReadOnly(new[] { AllowedSourceId, ForeignSourceId });
        return Task.FromResult(activeFixtureGrants);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) =>
        (await GetEnabledSourceIdsAsync(workspaceId, cancellationToken).ConfigureAwait(false))
        .Select(id => new SearchGrantVersion(id, 0)).ToArray(); // This immutable fixture has no re-grant operation.

    /// <inheritdoc />
    public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureWorkspace(workspaceId);
        var terms = SearchQueryRules.ValidateQuery(query);
        var scope = sourceScope.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<SearchHit> hits = Array.AsReadOnly(s_documents
            .Where(hit => scope.Contains(hit.SourceId) && terms.All(term => hit.Snippet.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToArray());
        return Task.FromResult(hits);
    }

    private static void EnsureWorkspace(string workspaceId)
    {
        if (!string.Equals(workspaceId, WorkspaceId, StringComparison.Ordinal))
        {
            throw new SearchWorkspaceMismatchException();
        }
    }
}
