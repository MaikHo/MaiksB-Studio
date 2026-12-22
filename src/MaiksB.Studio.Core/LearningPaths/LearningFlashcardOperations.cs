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

    /// <summary>Edits one saved card using its exact baseline from the selected workspace.</summary>
    public async Task<LearningFlashcardEditResult> UpdateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningFlashcardStore store, LearningFlashcardEditBaseline baseline, string front, string back,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(baseline);
        if (!Matches(selectedWorkspace, store) || !string.Equals(selectedWorkspace.Value, baseline.WorkspaceId, StringComparison.Ordinal))
            return new LearningFlashcardEditResult(LearningFlashcardOperationStatus.WorkspaceMismatch, null);
        if (!WorkspaceLearningFlashcard.IsCanonicalIdentity(baseline.LessonId) ||
            !WorkspaceLearningFlashcard.IsCanonicalIdentity(baseline.FlashcardId))
            return new LearningFlashcardEditResult(LearningFlashcardOperationStatus.InvalidFlashcard, null);
        if (!IsValidEdit(baseline.Front) || !IsValidEdit(baseline.Back) || !IsValidEdit(front) || !IsValidEdit(back))
            return new LearningFlashcardEditResult(LearningFlashcardOperationStatus.InvalidFlashcard, null);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await store.UpdateFlashcardAsync(baseline, front.Trim(), back.Trim(), cancellationToken).ConfigureAwait(false);
        return new LearningFlashcardEditResult(result.Status, result.Flashcard);
    }

    private static bool IsValidEdit(string? text) => !string.IsNullOrWhiteSpace(text) &&
        text.Length <= WorkspaceLearningFlashcard.MaximumSideLength && HasValidUtf16(text);
    private static bool HasValidUtf16(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (char.IsHighSurrogate(text[i])) { if (++i >= text.Length || !char.IsLowSurrogate(text[i])) return false; }
            else if (char.IsLowSurrogate(text[i])) return false;
        return true;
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
    LessonLimitReached,
    /// <summary>The saved sides changed after the edit baseline was captured.</summary>
    Stale,
    /// <summary>The card does not belong to the baseline lesson.</summary>
    LessonMismatch,
    /// <summary>The card identity no longer exists.</summary>
    NotFound
}

/// <summary>Immutable compare-and-update snapshot for one saved card.</summary>
/// <summary>Immutable compare-and-update snapshot containing workspace, owner, identity and saved sides.</summary>
/// <remarks>Exact-value comparison detects ordinary intervening edits, but not an A→B→A sequence.</remarks>
public sealed record LearningFlashcardEditBaseline(string WorkspaceId, string LessonId, string FlashcardId,
    string Front, string Back)
{
    /// <summary>Captures the saved identity, parent and sides.</summary>
    public static LearningFlashcardEditBaseline Capture(WorkspaceId workspace, WorkspaceLearningFlashcard card) =>
        new(workspace.Value, card.LessonId, card.Id, card.Front, card.Back);
}

/// <summary>Store result for an optimistic card update.</summary>
public sealed record LearningFlashcardEditStoreResult(LearningFlashcardOperationStatus Status,
    WorkspaceLearningFlashcard? Flashcard);
/// <summary>Result for an optimistic card update.</summary>
public sealed record LearningFlashcardEditResult(LearningFlashcardOperationStatus Status,
    WorkspaceLearningFlashcard? Flashcard);

/// <summary>Signals that a lesson has reached its flashcard-count limit.</summary>
public sealed class LearningFlashcardLimitReachedException : Exception { }

/// <summary>Outcome returned after creating one flashcard.</summary>
public sealed record LearningFlashcardWriteResult(LearningFlashcardOperationStatus Status,
    WorkspaceLearningFlashcard? Flashcard);

/// <summary>Outcome returned after listing one lesson's flashcards.</summary>
public sealed record LearningFlashcardListResult(LearningFlashcardOperationStatus Status,
    IReadOnlyList<WorkspaceLearningFlashcard> Flashcards);
