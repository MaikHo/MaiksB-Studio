namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Workspace-bound capability for manually authored lesson flashcards.</summary>
public interface IWorkspaceLearningFlashcardStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }
    /// <summary>Creates a flashcard only for an existing lesson in this workspace.</summary>
    Task CreateFlashcardAsync(WorkspaceLearningFlashcard flashcard, CancellationToken cancellationToken = default);
    /// <summary>Lists all flashcards for one existing lesson in stable creation and identifier order.</summary>
    Task<IReadOnlyList<WorkspaceLearningFlashcard>> ListFlashcardsAsync(string lessonId, CancellationToken cancellationToken = default);
    /// <summary>Updates both sides only when the workspace, lesson, identity and saved sides match the baseline.</summary>
    Task<LearningFlashcardEditStoreResult> UpdateFlashcardAsync(LearningFlashcardEditBaseline baseline,
        string front, string back, CancellationToken cancellationToken = default);
}
