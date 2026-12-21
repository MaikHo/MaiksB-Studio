using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Coordinates manual exercise creation and reads through the selected workspace capability.</summary>
public sealed class LearningExerciseOperations
{
    /// <summary>Creates a plain-text exercise only in the matching workspace and existing lesson.</summary>
    public async Task<LearningExerciseWriteResult> CreateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningExerciseStore store, string lessonId, string prompt, string? solutionHint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningExerciseWriteResult(LearningExerciseOperationStatus.WorkspaceMismatch, null);
        WorkspaceLearningExercise exercise;
        try { exercise = WorkspaceLearningExercise.Create(lessonId, prompt, solutionHint); }
        catch (ArgumentException) { return new LearningExerciseWriteResult(LearningExerciseOperationStatus.InvalidExercise, null); }
        cancellationToken.ThrowIfCancellationRequested();
        try { await store.CreateExerciseAsync(exercise, cancellationToken).ConfigureAwait(false); }
        catch (LearningLessonNotFoundException) { return new LearningExerciseWriteResult(LearningExerciseOperationStatus.LessonNotFound, null); }
        catch (LearningExerciseLimitReachedException) { return new LearningExerciseWriteResult(LearningExerciseOperationStatus.LessonLimitReached, null); }
        return new LearningExerciseWriteResult(LearningExerciseOperationStatus.Completed, exercise);
    }

    /// <summary>Reads an exercise only through the matching workspace capability.</summary>
    public async Task<LearningExerciseReadResult> GetAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningExerciseStore store, string exerciseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningExerciseReadResult(LearningExerciseOperationStatus.WorkspaceMismatch, null);
        var exercise = await store.GetExerciseAsync(exerciseId, cancellationToken).ConfigureAwait(false);
        return new LearningExerciseReadResult(exercise is null ? LearningExerciseOperationStatus.NotFound :
            LearningExerciseOperationStatus.Completed, exercise);
    }

    /// <summary>Lists exercises for one existing lesson only through the matching workspace capability.</summary>
    public async Task<LearningExerciseListResult> ListAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningExerciseStore store, string lessonId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningExerciseListResult(LearningExerciseOperationStatus.WorkspaceMismatch,
                Array.Empty<WorkspaceLearningExercise>());
        try
        {
            return new LearningExerciseListResult(LearningExerciseOperationStatus.Completed,
                await store.ListExercisesAsync(lessonId, cancellationToken).ConfigureAwait(false));
        }
        catch (LearningLessonNotFoundException)
        {
            return new LearningExerciseListResult(LearningExerciseOperationStatus.LessonNotFound,
                Array.Empty<WorkspaceLearningExercise>());
        }
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceLearningExerciseStore store) =>
        !string.IsNullOrEmpty(selectedWorkspace.Value) &&
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Safe outcome of a manual exercise operation.</summary>
public enum LearningExerciseOperationStatus
{
    /// <summary>The operation completed successfully.</summary>
    Completed,
    /// <summary>The selected workspace did not match the bound persistence capability.</summary>
    WorkspaceMismatch,
    /// <summary>The requested exercise was absent from this workspace.</summary>
    NotFound,
    /// <summary>The exercise values or lesson identifier were invalid.</summary>
    InvalidExercise,
    /// <summary>The requested parent lesson was absent from this workspace.</summary>
    LessonNotFound,
    /// <summary>The parent lesson already contains the maximum number of exercises.</summary>
    LessonLimitReached
}

/// <summary>Signals that an exercise's parent lesson does not exist in the bound workspace.</summary>
public sealed class LearningLessonNotFoundException : Exception { }

/// <summary>Signals that the parent lesson has reached its exercise-count limit.</summary>
public sealed class LearningExerciseLimitReachedException : Exception { }

/// <summary>Outcome for an exercise write request.</summary>
public sealed record LearningExerciseWriteResult(LearningExerciseOperationStatus Status, WorkspaceLearningExercise? Exercise);

/// <summary>Outcome for an exercise read request.</summary>
public sealed record LearningExerciseReadResult(LearningExerciseOperationStatus Status, WorkspaceLearningExercise? Exercise);

/// <summary>Outcome for an exercise list request.</summary>
public sealed record LearningExerciseListResult(LearningExerciseOperationStatus Status, IReadOnlyList<WorkspaceLearningExercise> Exercises);
