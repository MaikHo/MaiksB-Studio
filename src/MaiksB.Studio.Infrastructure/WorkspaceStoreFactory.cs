using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Persistence;

/// <summary>Opens validated SQLite workspace stores for an explicitly selected workspace.</summary>
public sealed class WorkspaceStoreFactory : IWorkspaceSessionFactory
{
    /// <inheritdoc />
    public async Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id,
        CancellationToken cancellationToken)
    {
        try { return await WorkspaceStore.OpenAsync(root, id, cancellationToken).ConfigureAwait(false); }
        catch (WorkspaceDatabaseException) { throw new WorkspaceOpenRejectedException(); }
    }
}
