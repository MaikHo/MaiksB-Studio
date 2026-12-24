namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Workspace-bound capability for authoritative manual learning paths.</summary>
public interface IWorkspaceLearningPathStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Creates one named learning path.</summary>
    Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default);

    /// <summary>Reads one path by its independent identifier.</summary>
    Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default);

    /// <summary>Lists paths in stable creation and identifier order.</summary>
    Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default);

    /// <summary>Updates the name of the identified path without changing its creation time; returns false if absent.</summary>
    Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default);
}
