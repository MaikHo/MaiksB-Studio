using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Coordinates manual flashcard creation and listing in the selected workspace.</summary>
public sealed class LearningFlashcardOperations
{
    /// <summary>Creates one manually authored flashcard only for a matching workspace and existing lesson.</summary>
    public async Task<LearningFlashcardWriteResult> CreateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningFlashcardStore store, string lessonId, string front, string back,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.WorkspaceMismatch, null);
        WorkspaceLearningFlashcard flashcard;
        try { flashcard = WorkspaceLearningFlashcard.Create(lessonId, front, back); }
        catch (ArgumentException) { return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.InvalidFlashcard, null); }
        cancellationToken.ThrowIfCancellationRequested();
        try { await store.CreateFlashcardAsync(flashcard, cancellationToken).ConfigureAwait(false); }
        catch (LearningLessonNotFoundException)
        { return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.LessonNotFound, null); }
        catch (LearningFlashcardLimitReachedException)
        { return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.LessonLimitReached, null); }
        return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.Completed, flashcard);
    }

    /// <summary>Lists cards for exactly one existing lesson through the matching workspace capability.</summary>
    public async Task<LearningFlashcardListResult> ListAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningFlashcardStore store, string lessonId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningFlashcardListResult(LearningFlashcardOperationStatus.WorkspaceMismatch,
                Array.Empty<WorkspaceLearningFlashcard>());
        if (!WorkspaceLearningFlashcard.IsCanonicalIdentity(lessonId))
            return new LearningFlashcardListResult(LearningFlashcardOperationStatus.InvalidFlashcard,
                Array.Empty<WorkspaceLearningFlashcard>());
        try
        {
            return new LearningFlashcardListResult(LearningFlashcardOperationStatus.Completed,
                await store.ListFlashcardsAsync(lessonId, cancellationToken).ConfigureAwait(false));
        }
        catch (LearningLessonNotFoundException)
        {
            return new LearningFlashcardListResult(LearningFlashcardOperationStatus.LessonNotFound,
                Array.Empty<WorkspaceLearningFlashcard>());
        }
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceLearningFlashcardStore store) =>
        !string.IsNullOrEmpty(selectedWorkspace.Value) &&
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Safe outcome of a manual flashcard operation.</summary>
public enum LearningFlashcardOperationStatus
{
    /// <summary>The operation completed successfully.</summary>
    Completed,
    /// <summary>The selected workspace did not match the bound persistence capability.</summary>
    WorkspaceMismatch,
    /// <summary>The flashcard values or lesson identifier were invalid.</summary>
    InvalidFlashcard,
    /// <summary>The requested parent lesson was absent from this workspace.</summary>
    LessonNotFound,
    /// <summary>The parent lesson already contains the maximum number of flashcards.</summary>
    LessonLimitReached
}

/// <summary>Signals that a lesson has reached its flashcard-count limit.</summary>
public sealed class LearningFlashcardLimitReachedException : Exception { }

/// <summary>Outcome returned after creating one flashcard.</summary>
public sealed record LearningFlashcardWriteResult(LearningFlashcardOperationStatus Status,
    WorkspaceLearningFlashcard? Flashcard);

/// <summary>Outcome returned after listing one lesson's flashcards.</summary>
public sealed record LearningFlashcardListResult(LearningFlashcardOperationStatus Status,
    IReadOnlyList<WorkspaceLearningFlashcard> Flashcards);
