namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Workspace-bound capability for manually authored lesson exercises.</summary>
public interface IWorkspaceLearningExerciseStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Creates one exercise only for an existing lesson in this workspace.</summary>
    Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default);

    /// <summary>Reads one exercise by its independent identifier; returns null when absent.</summary>
    Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default);

    /// <summary>Lists at most 200 exercises for one existing lesson in stable creation and identifier order.</summary>
    Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default);
}
