namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Restores one validated workspace snapshot into a new, isolated workspace root.</summary>
public interface IWorkspaceSnapshotRestorer
{
    /// <summary>Creates and verifies a new workspace without replacing an existing root or the snapshot.</summary>
    Task<WorkspaceRestoreResult> RestoreAsync(string snapshotPath, string targetRoot,
        CancellationToken cancellationToken = default);
}

/// <summary>Coordinates an explicit restore request through the application core.</summary>
public sealed class RestoreWorkspaceSnapshot
{
    /// <summary>Restores the selected snapshot only through the supplied restore capability.</summary>
    public Task<WorkspaceRestoreResult> ExecuteAsync(IWorkspaceSnapshotRestorer restorer,
        string snapshotPath, string targetRoot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(restorer);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRoot);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(new WorkspaceRestoreResult(WorkspaceRestoreStatus.Cancelled));
        return restorer.RestoreAsync(snapshotPath, targetRoot, cancellationToken);
    }
}

/// <summary>Safe outcome of a workspace snapshot restore request.</summary>
/// <param name="Status">The completed, rejected, cancelled, or conflicting outcome.</param>
/// <param name="WorkspaceId">The new identity when a workspace was published.</param>
public sealed record WorkspaceRestoreResult(WorkspaceRestoreStatus Status, WorkspaceId? WorkspaceId = null);

/// <summary>Result category exposed by the restore application contract.</summary>
public enum WorkspaceRestoreStatus
{
    /// <summary>A new workspace was verified and atomically published at the selected root.</summary>
    Restored,
    /// <summary>The snapshot or its stored data was incomplete, incompatible, or inconsistent.</summary>
    Rejected,
    /// <summary>The target already exists or was claimed by a concurrent publisher.</summary>
    TargetExists,
    /// <summary>The request was cancelled before publication.</summary>
    Cancelled,
    /// <summary>A safe restore could not be completed.</summary>
    Failed
}
