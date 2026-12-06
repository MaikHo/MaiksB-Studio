using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Tests;

/// <summary>Reads current grants through the workspace-bound application port in tests.</summary>
internal static class WorkspaceTestGrantReader
{
    public static async Task<IReadOnlyList<SourceGrant>> ReadEnabledAsync(IWorkspaceSession session,
        CancellationToken cancellationToken = default) =>
        (await ((IWorkspaceSourceGrantReader)session).ReadSourceGrantsAsync(session.Id, cancellationToken)
            .ConfigureAwait(false)).Where(grant => grant.IsEnabled).ToArray();
}
