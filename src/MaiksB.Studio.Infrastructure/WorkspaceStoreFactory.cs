namespace MaiksB.Studio.Persistence;

/// <summary>Opens an explicitly selected workspace through the SQLite infrastructure adapter.</summary>
public interface IWorkspaceStoreFactory
{
    /// <summary>Opens the workspace identified by the caller below its explicitly selected local data root.</summary>
    /// <param name="localDataRoot">The explicit root that stores workspace-specific directories.</param>
    /// <param name="workspaceId">The validated opaque workspace identity.</param>
    /// <param name="cancellationToken">Cancellation before database initialization.</param>
    /// <returns>The verified workspace adapter.</returns>
    Task<WorkspaceStore> OpenAsync(string localDataRoot, WorkspaceId workspaceId,
        CancellationToken cancellationToken = default);
}

/// <summary>Default composition adapter for opening validated SQLite workspace stores.</summary>
public sealed class WorkspaceStoreFactory : IWorkspaceStoreFactory
{
    /// <inheritdoc />
    public Task<WorkspaceStore> OpenAsync(string localDataRoot, WorkspaceId workspaceId,
        CancellationToken cancellationToken = default) =>
        WorkspaceStore.OpenAsync(localDataRoot, workspaceId, cancellationToken);
}
