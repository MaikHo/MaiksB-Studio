using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Coordinates manual lesson operations with the explicitly selected workspace capability.</summary>
public sealed class LearningLessonOperations
{
    /// <summary>Creates a lesson only through the matching workspace capability.</summary>
    public async Task<LearningLessonWriteResult> CreateAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningLessonStore store, string pathId, string title, string? text = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningLessonWriteResult(LearningLessonOperationStatus.WorkspaceMismatch, null);
        WorkspaceLearningLesson lesson;
        try { lesson = WorkspaceLearningLesson.Create(pathId, title, text); }
        catch (ArgumentException) { return new LearningLessonWriteResult(LearningLessonOperationStatus.InvalidLesson, null); }
        cancellationToken.ThrowIfCancellationRequested();
        try { await store.CreateLessonAsync(lesson, cancellationToken).ConfigureAwait(false); }
        catch (LearningPathNotFoundException) { return new LearningLessonWriteResult(LearningLessonOperationStatus.PathNotFound, null); }
        return new LearningLessonWriteResult(LearningLessonOperationStatus.Completed, lesson);
    }

    /// <summary>Reads one lesson only through the matching workspace capability.</summary>
    public async Task<LearningLessonReadResult> GetAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningLessonStore store, string lessonId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningLessonReadResult(LearningLessonOperationStatus.WorkspaceMismatch, null);
        var lesson = await store.GetLessonAsync(lessonId, cancellationToken).ConfigureAwait(false);
        return new LearningLessonReadResult(lesson is null ? LearningLessonOperationStatus.NotFound : LearningLessonOperationStatus.Completed, lesson);
    }

    /// <summary>Changes only the title of a lesson explicitly selected within its parent path.</summary>
    public async Task<LearningLessonWriteResult> RenameAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningLessonStore store, string pathId, string lessonId, string title,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningLessonWriteResult(LearningLessonOperationStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        var existing = await store.GetLessonAsync(lessonId, cancellationToken).ConfigureAwait(false);
        if (existing is null) return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        if (!string.Equals(existing.PathId, pathId, StringComparison.Ordinal))
            return new LearningLessonWriteResult(LearningLessonOperationStatus.ParentMismatch, null);
        WorkspaceLearningLesson renamed;
        try { renamed = existing.WithTitle(title); }
        catch (ArgumentException) { return new LearningLessonWriteResult(LearningLessonOperationStatus.InvalidLesson, null); }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var updated = await store.UpdateLessonTitleAsync(pathId, lessonId, renamed.Title, cancellationToken).ConfigureAwait(false);
            return updated is not null
                ? new LearningLessonWriteResult(LearningLessonOperationStatus.Completed, updated)
                : new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        }
        catch (LearningPathNotFoundException)
        {
            return new LearningLessonWriteResult(LearningLessonOperationStatus.PathNotFound, null);
        }
    }

    /// <summary>Changes only the text of a lesson explicitly selected within its parent path.</summary>
    public async Task<LearningLessonWriteResult> UpdateTextAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningLessonStore store, string pathId, string lessonId, string? text,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningLessonWriteResult(LearningLessonOperationStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        var existing = await store.GetLessonAsync(lessonId, cancellationToken).ConfigureAwait(false);
        if (existing is null) return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        if (!string.Equals(existing.PathId, pathId, StringComparison.Ordinal))
            return new LearningLessonWriteResult(LearningLessonOperationStatus.ParentMismatch, null);
        try { _ = existing.WithText(text); }
        catch (ArgumentException) { return new LearningLessonWriteResult(LearningLessonOperationStatus.InvalidLesson, null); }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var updated = await store.UpdateLessonTextAsync(pathId, lessonId, text, cancellationToken).ConfigureAwait(false);
            return updated is not null
                ? new LearningLessonWriteResult(LearningLessonOperationStatus.Completed, updated)
                : new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        }
        catch (LearningPathNotFoundException)
        {
            return new LearningLessonWriteResult(LearningLessonOperationStatus.PathNotFound, null);
        }
    }

    /// <summary>Sets or clears completion only for the lesson in the matching workspace and path.</summary>
    public async Task<LearningLessonWriteResult> SetCompletionAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningLessonStore store, string pathId, string lessonId, bool isCompleted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store))
            return new LearningLessonWriteResult(LearningLessonOperationStatus.WorkspaceMismatch, null);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var updated = await store.UpdateLessonCompletionAsync(pathId, lessonId, isCompleted, cancellationToken)
                .ConfigureAwait(false);
            return updated is not null
                ? new LearningLessonWriteResult(LearningLessonOperationStatus.Completed, updated)
                : new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        }
        catch (LearningPathNotFoundException)
        {
            return new LearningLessonWriteResult(LearningLessonOperationStatus.PathNotFound, null);
        }
    }

    /// <summary>Lists lessons for one path only through the matching workspace capability.</summary>
    public async Task<LearningLessonListResult> ListAsync(WorkspaceId selectedWorkspace,
        IWorkspaceLearningLessonStore store, string pathId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new LearningLessonListResult(LearningLessonOperationStatus.WorkspaceMismatch, Array.Empty<WorkspaceLearningLesson>());
        try
        {
            return new LearningLessonListResult(LearningLessonOperationStatus.Completed,
                await store.ListLessonsAsync(pathId, cancellationToken).ConfigureAwait(false));
        }
        catch (LearningPathNotFoundException)
        {
            return new LearningLessonListResult(LearningLessonOperationStatus.PathNotFound, Array.Empty<WorkspaceLearningLesson>());
        }
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceLearningLessonStore store) =>
        !string.IsNullOrEmpty(selectedWorkspace.Value) &&
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Safe outcome of a manual lesson operation.</summary>
public enum LearningLessonOperationStatus
{
    /// <summary>The operation completed successfully.</summary>
    Completed,
    /// <summary>The selected workspace did not match the bound persistence capability.</summary>
    WorkspaceMismatch,
    /// <summary>The requested lesson was absent from this workspace.</summary>
    NotFound,
    /// <summary>The lesson values or path identifier were invalid.</summary>
    InvalidLesson,
    /// <summary>The requested parent path was absent from this workspace.</summary>
    PathNotFound,
    /// <summary>The lesson belongs to a different parent path.</summary>
    ParentMismatch
}

/// <summary>Signals that a lesson's parent path does not exist in the bound workspace.</summary>
public sealed class LearningPathNotFoundException : Exception { }

/// <summary>Outcome for a lesson write request.</summary>
public sealed record LearningLessonWriteResult(LearningLessonOperationStatus Status, WorkspaceLearningLesson? Lesson);

/// <summary>Outcome for a lesson read request.</summary>
public sealed record LearningLessonReadResult(LearningLessonOperationStatus Status, WorkspaceLearningLesson? Lesson);

/// <summary>Outcome for a lesson list request.</summary>
public sealed record LearningLessonListResult(LearningLessonOperationStatus Status, IReadOnlyList<WorkspaceLearningLesson> Lessons);
