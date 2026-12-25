using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>A manually recorded outcome for one exercise in one selected workspace.</summary>
/// <remarks>This value does not calculate progress or a review schedule. Both timestamps are supplied by the caller.</remarks>
public sealed record WorkspaceLearningExerciseAttempt
{
    /// <summary>Maximum number of retained attempts for one exercise.</summary>
    public const int MaximumPerExercise = 200;

    private WorkspaceLearningExerciseAttempt(string id, string workspaceId, string lessonId, string exerciseId,
        LearningExerciseAttemptOutcome outcome, DateTimeOffset attemptedAtUtc, DateTimeOffset? nextReviewAtUtc)
    {
        Id = id;
        WorkspaceId = workspaceId;
        LessonId = lessonId;
        ExerciseId = exerciseId;
        Outcome = outcome;
        AttemptedAtUtc = attemptedAtUtc;
        NextReviewAtUtc = nextReviewAtUtc;
    }

    /// <summary>Stable independent identifier for this attempt.</summary>
    public string Id { get; }

    /// <summary>Workspace that owns this attempt.</summary>
    public string WorkspaceId { get; }

    /// <summary>Lesson containing the attempted exercise.</summary>
    public string LessonId { get; }

    /// <summary>Exercise that was attempted.</summary>
    public string ExerciseId { get; }

    /// <summary>Explicit user-recorded outcome.</summary>
    public LearningExerciseAttemptOutcome Outcome { get; }

    /// <summary>Caller-supplied UTC time of the attempt.</summary>
    public DateTimeOffset AttemptedAtUtc { get; }

    /// <summary>Optional caller-selected UTC time for a next review; no due state is inferred.</summary>
    public DateTimeOffset? NextReviewAtUtc { get; }

    /// <summary>Creates a manually recorded attempt for the supplied exercise and workspace.</summary>
    public static WorkspaceLearningExerciseAttempt Create(WorkspaceId workspaceId,
        WorkspaceLearningExercise exercise, LearningExerciseAttemptOutcome outcome, DateTimeOffset attemptedAtUtc,
        DateTimeOffset? nextReviewAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(exercise);
        if (string.IsNullOrEmpty(workspaceId.Value) || !Enum.IsDefined(outcome) ||
            attemptedAtUtc.Offset != TimeSpan.Zero ||
            nextReviewAtUtc is { } next && (next.Offset != TimeSpan.Zero || next < attemptedAtUtc))
            throw new ArgumentException("Ungültiger Übungsversuch.");

        return new WorkspaceLearningExerciseAttempt(Guid.NewGuid().ToString("N"), workspaceId.Value,
            exercise.LessonId, exercise.Id, outcome, attemptedAtUtc, nextReviewAtUtc);
    }

    /// <summary>Validates and reconstructs a persisted attempt without changing its values.</summary>
    public static bool TryCreateStored(string id, string workspaceId, string lessonId, string exerciseId,
        LearningExerciseAttemptOutcome outcome, long attemptedAtUtcTicks, long? nextReviewAtUtcTicks,
        out WorkspaceLearningExerciseAttempt? attempt)
    {
        attempt = null;
        if (!IsCanonicalId(id) || !MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(workspaceId, out _) ||
            !IsCanonicalId(lessonId) ||
            !IsCanonicalId(exerciseId) || !Enum.IsDefined(outcome) ||
            attemptedAtUtcTicks < DateTimeOffset.MinValue.UtcTicks ||
            attemptedAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks ||
            nextReviewAtUtcTicks is { } nextTicks &&
                (nextTicks < DateTimeOffset.MinValue.UtcTicks || nextTicks > DateTimeOffset.MaxValue.UtcTicks) ||
            nextReviewAtUtcTicks is { } next && next < attemptedAtUtcTicks)
            return false;

        attempt = new WorkspaceLearningExerciseAttempt(id, workspaceId, lessonId, exerciseId, outcome,
            new DateTimeOffset(attemptedAtUtcTicks, TimeSpan.Zero), nextReviewAtUtcTicks is { } ticks
                ? new DateTimeOffset(ticks, TimeSpan.Zero) : null);
        return true;
    }

    private static bool IsCanonicalId(string? value) => value is not null &&
        Guid.TryParseExact(value, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);
}

/// <summary>Manual outcomes that do not imply a score or scheduling formula.</summary>
public enum LearningExerciseAttemptOutcome
{
    /// <summary>The user recorded that the exercise was answered correctly.</summary>
    Correct,
    /// <summary>The user recorded that the exercise was answered incorrectly.</summary>
    Incorrect,
    /// <summary>The user recorded that the exercise was not answered.</summary>
    Unanswered
}
