using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Coordinates manual learning-path operations with the explicitly selected workspace capability.</summary>
public sealed class LearningPathOperations
{
    /// <summary>Creates a named path only in the store bound to the selected workspace identity.</summary>
    public async Task<LearningPathWriteResult> CreateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningPathStore store, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningPathWriteResult(LearningPathOperationStatus.WorkspaceMismatch, null);
        var path = WorkspaceLearningPath.Create(name);
        await store.CreateLearningPathAsync(path, cancellationToken).ConfigureAwait(false);
        return new LearningPathWriteResult(LearningPathOperationStatus.Completed, path);
    }

    /// <summary>Lists paths only from the store bound to the selected workspace identity.</summary>
    public async Task<LearningPathListResult> ListAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningPathStore store, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningPathListResult(LearningPathOperationStatus.WorkspaceMismatch, Array.Empty<WorkspaceLearningPath>());
        return new LearningPathListResult(LearningPathOperationStatus.Completed,
            await store.ListLearningPathsAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Reads a path only from the store bound to the selected workspace identity.</summary>
    public async Task<LearningPathReadResult> GetAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningPathStore store, string pathId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningPathReadResult(LearningPathOperationStatus.WorkspaceMismatch, null);
        var path = await store.GetLearningPathAsync(pathId, cancellationToken).ConfigureAwait(false);
        return new LearningPathReadResult(path is null ? LearningPathOperationStatus.NotFound : LearningPathOperationStatus.Completed, path);
    }

    /// <summary>Renames an existing path only through the capability bound to the selected workspace.</summary>
    public async Task<LearningPathWriteResult> RenameAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningPathStore store, string pathId, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningPathWriteResult(LearningPathOperationStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        var existing = await store.GetLearningPathAsync(pathId, cancellationToken).ConfigureAwait(false);
        if (existing is null) return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);

        WorkspaceLearningPath renamed;
        try { renamed = existing.Rename(name); }
        catch (ArgumentException) { return new LearningPathWriteResult(LearningPathOperationStatus.InvalidName, null); }
        cancellationToken.ThrowIfCancellationRequested();
        if (!await store.UpdateLearningPathAsync(renamed, cancellationToken).ConfigureAwait(false))
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        return new LearningPathWriteResult(LearningPathOperationStatus.Completed, renamed);
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceLearningPathStore store) =>
        !string.IsNullOrEmpty(selectedWorkspace.Value) &&
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Outcome for a path write request.</summary>
public sealed record LearningPathWriteResult(LearningPathOperationStatus Status, WorkspaceLearningPath? Path);

/// <summary>Outcome for a path read request.</summary>
public sealed record LearningPathReadResult(LearningPathOperationStatus Status, WorkspaceLearningPath? Path);

/// <summary>Outcome for a path list request.</summary>
public sealed record LearningPathListResult(LearningPathOperationStatus Status, IReadOnlyList<WorkspaceLearningPath> Paths);

/// <summary>Safe outcome of a manual learning-path operation.</summary>
public enum LearningPathOperationStatus
{
    /// <summary>The operation completed successfully.</summary>
    Completed,
    /// <summary>The selected workspace did not match the bound persistence capability.</summary>
    WorkspaceMismatch,
    /// <summary>The requested path was not present in the selected workspace.</summary>
    NotFound,
    /// <summary>The requested path name did not satisfy the existing model validation rules.</summary>
    InvalidName
}
