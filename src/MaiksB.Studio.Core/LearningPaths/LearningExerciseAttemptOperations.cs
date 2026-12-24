using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Builds a manually recorded exercise attempt from an exercise read through the selected workspace capability.</summary>
public sealed class LearningExerciseAttemptOperations
{
    /// <summary>Persists an explicitly recorded attempt only through its selected workspace capability.</summary>
    public async Task<LearningExerciseAttemptWriteResult> PersistAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningExerciseAttemptStore store, WorkspaceLearningExerciseAttempt attempt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(attempt);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(selectedWorkspace.Value) ||
            !string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal) ||
            !string.Equals(selectedWorkspace.Value, attempt.WorkspaceId, StringComparison.Ordinal))
            return new LearningExerciseAttemptWriteResult(LearningExerciseAttemptWriteStatus.WorkspaceMismatch, null);
        if (!WorkspaceLearningExerciseAttempt.TryCreateStored(attempt.Id, attempt.WorkspaceId, attempt.LessonId,
                attempt.ExerciseId, attempt.Outcome, attempt.AttemptedAtUtc.UtcTicks,
                attempt.NextReviewAtUtc?.UtcTicks, out _))
            return new LearningExerciseAttemptWriteResult(LearningExerciseAttemptWriteStatus.InvalidAttempt, null);
        cancellationToken.ThrowIfCancellationRequested();
        return await store.CreateAsync(attempt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Records an in-memory attempt after confirming the exercise exists in the selected workspace.</summary>
    /// <remarks>This use case does not persist the attempt or calculate progress or a review schedule.</remarks>
    public async Task<LearningExerciseAttemptRecordResult> RecordAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningExerciseStore store, string exerciseId, LearningExerciseAttemptOutcome outcome,
        DateTimeOffset attemptedAtUtc, DateTimeOffset? nextReviewAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrEmpty(selectedWorkspace.Value) ||
            !string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal))
            return new LearningExerciseAttemptRecordResult(LearningExerciseAttemptRecordStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        var exercise = await store.GetExerciseAsync(exerciseId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (exercise is null)
            return new LearningExerciseAttemptRecordResult(LearningExerciseAttemptRecordStatus.ExerciseNotFound, null);
        try
        {
            return new LearningExerciseAttemptRecordResult(LearningExerciseAttemptRecordStatus.Completed,
                WorkspaceLearningExerciseAttempt.Create(selectedWorkspace, exercise, outcome, attemptedAtUtc,
                    nextReviewAtUtc));
        }
        catch (ArgumentException)
        {
            return new LearningExerciseAttemptRecordResult(LearningExerciseAttemptRecordStatus.InvalidAttempt, null);
        }
    }
}

/// <summary>Typed result for constructing a manually recorded exercise attempt.</summary>
public sealed record LearningExerciseAttemptRecordResult(LearningExerciseAttemptRecordStatus Status,
    WorkspaceLearningExerciseAttempt? Attempt);

/// <summary>Safe outcome of a manual attempt-recording request.</summary>
public enum LearningExerciseAttemptRecordStatus
{
    /// <summary>The in-memory attempt was constructed.</summary>
    Completed,
    /// <summary>The selected workspace did not match the bound exercise capability.</summary>
    WorkspaceMismatch,
    /// <summary>The requested exercise was absent from this workspace.</summary>
    ExerciseNotFound,
    /// <summary>The outcome or supplied timestamps were invalid.</summary>
    InvalidAttempt
}
