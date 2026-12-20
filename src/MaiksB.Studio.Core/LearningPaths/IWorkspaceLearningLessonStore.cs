namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Workspace-bound capability for authoritative manually authored lessons.</summary>
public interface IWorkspaceLearningLessonStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Creates one lesson for an existing path in this workspace.</summary>
    Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default);

    /// <summary>Updates the title of an existing lesson in its existing parent path.</summary>
    Task<bool> UpdateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default);

    /// <summary>Reads one lesson by its independent identifier.</summary>
    Task<WorkspaceLearningLesson?> GetLessonAsync(string lessonId, CancellationToken cancellationToken = default);

    /// <summary>Lists lessons for one path in stable creation and identifier order.</summary>
    Task<IReadOnlyList<WorkspaceLearningLesson>> ListLessonsAsync(string pathId, CancellationToken cancellationToken = default);
}
