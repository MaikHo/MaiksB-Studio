using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Tests;

/// <summary>Deterministic test adapter at the real workspace-bound search port.</summary>
internal sealed class DelegateSearchIndex(IWorkspaceSession workspace,
    Func<IWorkspaceSession, string, int, CancellationToken, Task<IReadOnlyList<SearchHit>>> search) : ISearchIndex
{
    public async Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken)
    {
        EnsureWorkspace(workspaceId);
        return (await workspace.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false))
            .Select(source => source.SourceId).ToArray();
    }

    public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
        IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
    {
        EnsureWorkspace(workspaceId);
        ArgumentNullException.ThrowIfNull(sourceScope);
        return search(workspace, query, limit, cancellationToken);
    }

    private void EnsureWorkspace(string workspaceId)
    {
        if (!string.Equals(workspace.Id, workspaceId, StringComparison.Ordinal))
            throw new InvalidOperationException("Workspace mismatch in test adapter.");
    }
}
