namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Workspace-bound capability for authoritative manually recorded exercise attempts.</summary>
public interface IWorkspaceLearningExerciseAttemptStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Inserts one attempt without replacing an existing attempt ID.</summary>
    Task<LearningExerciseAttemptWriteResult> CreateAsync(WorkspaceLearningExerciseAttempt attempt,
        CancellationToken cancellationToken = default);

    /// <summary>Lists retained attempts for one exact lesson and exercise in deterministic order.</summary>
    Task<LearningExerciseAttemptListResult> ListAsync(string lessonId, string exerciseId,
        CancellationToken cancellationToken = default);
}

/// <summary>Typed result for inserting one manually recorded attempt.</summary>
public sealed record LearningExerciseAttemptWriteResult(LearningExerciseAttemptWriteStatus Status,
    WorkspaceLearningExerciseAttempt? Attempt);

/// <summary>Safe outcome of inserting one attempt.</summary>
public enum LearningExerciseAttemptWriteStatus
{
    /// <summary>The attempt was inserted.</summary>
    Completed,
    /// <summary>The selected workspace and store workspace differ.</summary>
    WorkspaceMismatch,
    /// <summary>The attempt value is invalid for this workspace.</summary>
    InvalidAttempt,
    /// <summary>The referenced lesson or exercise is absent.</summary>
    NotFound,
    /// <summary>The exercise belongs to a different lesson.</summary>
    LessonMismatch,
    /// <summary>The exercise has reached the retained-attempt limit.</summary>
    LimitReached,
    /// <summary>An attempt with the same stable ID already exists.</summary>
    DuplicateId
}

/// <summary>Typed result for listing one exercise's manually recorded attempts.</summary>
public sealed record LearningExerciseAttemptListResult(LearningExerciseAttemptWriteStatus Status,
    IReadOnlyList<WorkspaceLearningExerciseAttempt> Attempts);
