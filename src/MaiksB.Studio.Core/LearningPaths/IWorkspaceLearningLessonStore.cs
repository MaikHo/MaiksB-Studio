namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Workspace-bound capability for authoritative manually authored lessons.</summary>
public interface IWorkspaceLearningLessonStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Creates one lesson for an existing path in this workspace.</summary>
    Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default);

    /// <summary>Changes only the title of an existing lesson in its existing parent path and returns the stored lesson.</summary>
    Task<WorkspaceLearningLesson?> UpdateLessonTitleAsync(string pathId, string lessonId, string title,
        CancellationToken cancellationToken = default);

    /// <summary>Changes only the text of an existing lesson in its existing parent path and returns the stored lesson.</summary>
    Task<WorkspaceLearningLesson?> UpdateLessonTextAsync(string pathId, string lessonId, string? text,
        CancellationToken cancellationToken = default);

    /// <summary>Changes only the explicit completion state of an existing lesson in its parent path.</summary>
    Task<WorkspaceLearningLesson?> UpdateLessonCompletionAsync(string pathId, string lessonId, bool isCompleted,
        CancellationToken cancellationToken = default);

    /// <summary>Reads one lesson by its independent identifier.</summary>
    Task<WorkspaceLearningLesson?> GetLessonAsync(string lessonId, CancellationToken cancellationToken = default);

    /// <summary>Lists lessons for one path in stable creation and identifier order.</summary>
    Task<IReadOnlyList<WorkspaceLearningLesson>> ListLessonsAsync(string pathId, CancellationToken cancellationToken = default);
}
