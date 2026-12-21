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

    /// <summary>Edits one existing exercise using an exact saved-value baseline from the same selected workspace.</summary>
    /// <remarks>The baseline uses value equality. An intervening A→B→A change is indistinguishable from no change and is not a monotonic revision proof.</remarks>
    public async Task<LearningExerciseEditResult> UpdateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningExerciseStore store, LearningExerciseEditBaseline baseline, string prompt,
        string? solutionHint, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(baseline);
        if (!Matches(selectedWorkspace, store) ||
            !string.Equals(selectedWorkspace.Value, baseline.WorkspaceId, StringComparison.Ordinal))
            return new LearningExerciseEditResult(LearningExerciseOperationStatus.WorkspaceMismatch, null);
        if (!WorkspaceLearningExercise.IsCanonicalIdentity(baseline.LessonId) ||
            !WorkspaceLearningExercise.IsCanonicalIdentity(baseline.ExerciseId))
            return new LearningExerciseEditResult(LearningExerciseOperationStatus.InvalidExercise, null);
        if (!WorkspaceLearningExercise.TryNormalizeEditableText(baseline.Prompt, baseline.SolutionHint,
                out var expectedPrompt, out var expectedHint) ||
            !string.Equals(expectedPrompt, baseline.Prompt, StringComparison.Ordinal) ||
            !string.Equals(expectedHint, baseline.SolutionHint, StringComparison.Ordinal) ||
            !WorkspaceLearningExercise.TryNormalizeEditableText(prompt, solutionHint, out var normalizedPrompt,
                out var normalizedHint))
            return new LearningExerciseEditResult(LearningExerciseOperationStatus.InvalidExercise, null);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await store.UpdateExerciseAsync(baseline, normalizedPrompt!, normalizedHint, cancellationToken)
            .ConfigureAwait(false);
        return new LearningExerciseEditResult(result.Status, result.Exercise);
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceLearningExerciseStore store) =>
        !string.IsNullOrEmpty(selectedWorkspace.Value) &&
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Immutable optimistic baseline for one existing exercise in one explicitly selected workspace.</summary>
/// <remarks>Editable values are compared by exact equality. An A→B→A sequence cannot be detected without a revision counter.</remarks>
public sealed record LearningExerciseEditBaseline(string WorkspaceId, string LessonId, string ExerciseId,
    string Prompt, string? SolutionHint)
{
    /// <summary>Captures the editable values and immutable owner/identity of an exercise read in this workspace.</summary>
    public static LearningExerciseEditBaseline Capture(WorkspaceId workspace, WorkspaceLearningExercise exercise)
    {
        ArgumentNullException.ThrowIfNull(exercise);
        return new LearningExerciseEditBaseline(workspace.Value, exercise.LessonId, exercise.Id, exercise.Prompt,
            exercise.SolutionHint);
    }
}

/// <summary>Outcome returned by the workspace adapter for a compare-and-update operation.</summary>
public sealed record LearningExerciseEditStoreResult(LearningExerciseOperationStatus Status,
    WorkspaceLearningExercise? Exercise);

/// <summary>Typed outcome of editing an existing exercise's prompt and optional hint.</summary>
public sealed record LearningExerciseEditResult(LearningExerciseOperationStatus Status,
    WorkspaceLearningExercise? Exercise);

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
    LessonLimitReached,
    /// <summary>The exercise no longer has the expected prompt and hint.</summary>
    Stale,
    /// <summary>The exercise is not owned by the lesson selected in the baseline.</summary>
    LessonMismatch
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
