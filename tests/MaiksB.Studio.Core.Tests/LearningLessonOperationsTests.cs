using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class LearningLessonOperationsTests
{
    [Fact]
    public async Task CreateReadAndListRequireTheMatchingWorkspaceAndKeepLessonIdentity()
    {
        var firstId = WorkspaceId.Create();
        var otherId = WorkspaceId.Create();
        var store = new MemoryLessonStore(firstId.Value);
        var operations = new LearningLessonOperations();
        var path = WorkspaceLearningPath.Create("path");
        store.Paths.Add(path.Id);

        var wrong = await operations.CreateAsync(otherId, store, path.Id, "Lesson");
        Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch, wrong.Status);
        Assert.Empty(store.Lessons);

        var created = await operations.CreateAsync(firstId, store, path.Id, " Lesson ", " short text ");
        var lesson = Assert.IsType<WorkspaceLearningLesson>(created.Lesson);
        Assert.Equal("Lesson", lesson.Title);
        Assert.Equal("short text", lesson.Text);
        Assert.Equal(lesson, (await operations.GetAsync(firstId, store, lesson.Id)).Lesson);
        Assert.Equal(lesson, Assert.Single((await operations.ListAsync(firstId, store, path.Id)).Lessons));
        Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
            (await operations.ListAsync(otherId, store, path.Id)).Status);
    }

    [Fact]
    public async Task InvalidLessonAndMissingPathAreReportedWithoutCreatingAnything()
    {
        var workspaceId = WorkspaceId.Create();
        var store = new MemoryLessonStore(workspaceId.Value);
        var operations = new LearningLessonOperations();
        var pathId = WorkspaceLearningPath.Create("path").Id;

        Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
            (await operations.CreateAsync(workspaceId, store, "bad path", "Lesson")).Status);
        Assert.Equal(LearningLessonOperationStatus.PathNotFound,
            (await operations.CreateAsync(workspaceId, store, pathId, "Lesson")).Status);
        Assert.Equal(LearningLessonOperationStatus.PathNotFound,
            (await operations.ListAsync(workspaceId, store, pathId)).Status);
        Assert.Empty(store.Lessons);
    }

    [Fact]
    public async Task RenameChangesOnlyTitleForSelectedWorkspacePathAndHonorsCancellation()
    {
        var workspaceId = WorkspaceId.Create();
        var otherId = WorkspaceId.Create();
        var store = new MemoryLessonStore(workspaceId.Value);
        var pathId = WorkspaceLearningPath.Create("path").Id;
        var otherPathId = WorkspaceLearningPath.Create("other").Id;
        store.Paths.UnionWith([pathId, otherPathId]);
        var original = WorkspaceLearningLesson.Create(pathId, "Old", "Text");
        store.Lessons.Add(original);
        var operations = new LearningLessonOperations();

        Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
            (await operations.RenameAsync(otherId, store, pathId, original.Id, "New")).Status);
        Assert.Equal(LearningLessonOperationStatus.ParentMismatch,
            (await operations.RenameAsync(workspaceId, store, otherPathId, original.Id, "New")).Status);
        Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
            (await operations.RenameAsync(workspaceId, store, pathId, original.Id, " ")).Status);
        Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
            (await operations.RenameAsync(workspaceId, store, pathId, original.Id,
                new string('x', WorkspaceLearningLesson.MaximumTitleLength + 1))).Status);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.RenameAsync(workspaceId, store, pathId, original.Id, "New", cancelled.Token));
        Assert.Equal(original, Assert.Single(store.Lessons));

        var result = await operations.RenameAsync(workspaceId, store, pathId, original.Id, "  New title  ");
        Assert.Equal(LearningLessonOperationStatus.Completed, result.Status);
        Assert.Equal(original.Id, result.Lesson!.Id);
        Assert.Equal(pathId, result.Lesson.PathId);
        Assert.Equal(original.CreatedAtUtc, result.Lesson.CreatedAtUtc);
        Assert.Equal("Text", result.Lesson.Text);
        Assert.Equal("New title", result.Lesson.Title);
    }

    [Fact]
    public async Task UpdateTextUsesLessonRulesAndPreservesIdentityAndCurrentTitle()
    {
        var workspaceId = WorkspaceId.Create();
        var otherId = WorkspaceId.Create();
        var store = new MemoryLessonStore(workspaceId.Value);
        var pathId = WorkspaceLearningPath.Create("path").Id;
        var otherPathId = WorkspaceLearningPath.Create("other").Id;
        store.Paths.UnionWith([pathId, otherPathId]);
        var original = WorkspaceLearningLesson.Create(pathId, "Original title", "old text");
        store.Lessons.Add(original);
        var operations = new LearningLessonOperations();

        Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
            (await operations.UpdateTextAsync(otherId, store, pathId, original.Id, "No write")).Status);
        Assert.Equal(LearningLessonOperationStatus.ParentMismatch,
            (await operations.UpdateTextAsync(workspaceId, store, otherPathId, original.Id, "No write")).Status);
        Assert.Equal(LearningLessonOperationStatus.NotFound,
            (await operations.UpdateTextAsync(workspaceId, store, pathId, Guid.NewGuid().ToString("N"), "No write")).Status);
        Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
            (await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id,
                new string('x', WorkspaceLearningLesson.MaximumTextLength + 1))).Status);

        var changed = await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id, "  new text  ");
        Assert.Equal(LearningLessonOperationStatus.Completed, changed.Status);
        Assert.Equal("new text", changed.Lesson!.Text);
        Assert.Equal(original.Id, changed.Lesson.Id);
        Assert.Equal(original.PathId, changed.Lesson.PathId);
        Assert.Equal(original.Title, changed.Lesson.Title);
        Assert.Equal(original.CreatedAtUtc, changed.Lesson.CreatedAtUtc);

        var emptied = await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id, "   ");
        Assert.Null(emptied.Lesson!.Text);
        var nulled = await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id, null);
        Assert.Null(nulled.Lesson!.Text);
        var bounded = await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id,
            new string('x', WorkspaceLearningLesson.MaximumTextLength));
        Assert.Equal(WorkspaceLearningLesson.MaximumTextLength, bounded.Lesson!.Text!.Length);
        Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
            (await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id,
                new string('x', WorkspaceLearningLesson.MaximumTextLength + 1))).Status);

        store.BeforeTextPatch = () =>
        {
            var current = Assert.Single(store.Lessons);
            store.Lessons[0] = current.WithTitle("Renamed after core read");
        };
        var raced = await operations.UpdateTextAsync(workspaceId, store, pathId, original.Id, "after rename");
        Assert.Equal("Renamed after core read", raced.Lesson!.Title);
        Assert.Equal("after rename", raced.Lesson.Text);
    }

    [Fact]
    public async Task CompletionRequiresMatchingWorkspaceAndPathAndCanBeReversed()
    {
        var workspaceId = WorkspaceId.Create();
        var otherId = WorkspaceId.Create();
        var store = new MemoryLessonStore(workspaceId.Value);
        var pathId = WorkspaceLearningPath.Create("path").Id;
        var otherPathId = WorkspaceLearningPath.Create("other").Id;
        store.Paths.UnionWith([pathId, otherPathId]);
        var original = WorkspaceLearningLesson.Create(pathId, "Title", "Text");
        store.Lessons.Add(original);
        var operations = new LearningLessonOperations();

        Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
            (await operations.SetCompletionAsync(otherId, store, pathId, original.Id, true)).Status);
        Assert.Equal(LearningLessonOperationStatus.NotFound,
            (await operations.SetCompletionAsync(workspaceId, store, otherPathId, original.Id, true)).Status);
        var completed = await operations.SetCompletionAsync(workspaceId, store, pathId, original.Id, true);
        Assert.Equal(LearningLessonOperationStatus.Completed, completed.Status);
        Assert.True(completed.Lesson!.IsCompleted);
        Assert.Equal("Title", completed.Lesson.Title);
        Assert.Equal("Text", completed.Lesson.Text);
        Assert.Equal(original.Id, completed.Lesson.Id);
        Assert.Equal(original.CreatedAtUtc, completed.Lesson.CreatedAtUtc);
        var reopened = await operations.SetCompletionAsync(workspaceId, store, pathId, original.Id, false);
        Assert.Equal(LearningLessonOperationStatus.Completed, reopened.Status);
        Assert.False(reopened.Lesson!.IsCompleted);
    }

    [Fact]
    public void StoredLessonRequiresValidUnicodeWithoutChangingValidText()
    {
        var path = WorkspaceLearningPath.Create("Path");
        var lesson = WorkspaceLearningLesson.Create(path.Id, "Titel \U0001F680", "Grüße \U0001F680");
        Assert.True(WorkspaceLearningLesson.TryCreateStored(lesson.Id, path.Id, lesson.Title, lesson.Text,
            lesson.CreatedAtUtc.UtcTicks, out var stored));
        Assert.Equal(lesson, stored);
        foreach (var malformed in new[] { "title" + (char)0xd800, "text" + (char)0xdc00 })
        {
            Assert.False(WorkspaceLearningLesson.TryCreateStored(lesson.Id, path.Id, malformed, lesson.Text,
                lesson.CreatedAtUtc.UtcTicks, out _));
            Assert.False(WorkspaceLearningLesson.TryCreateStored(lesson.Id, path.Id, lesson.Title, malformed,
                lesson.CreatedAtUtc.UtcTicks, out _));
        }
    }

    private sealed class MemoryLessonStore(string workspaceId) : IWorkspaceLearningLessonStore
    {
        public string WorkspaceId => workspaceId;
        public List<WorkspaceLearningLesson> Lessons { get; } = [];
        public HashSet<string> Paths { get; } = [];
        public Action? BeforeTextPatch { get; set; }

        public Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Paths.Contains(lesson.PathId)) throw new LearningPathNotFoundException();
            if (Lessons.Any(item => item.Id == lesson.Id)) throw new InvalidOperationException("duplicate id");
            Lessons.Add(lesson);
            return Task.CompletedTask;
        }

        public Task<WorkspaceLearningLesson?> UpdateLessonTitleAsync(string pathId, string lessonId, string title,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Paths.Contains(pathId)) throw new LearningPathNotFoundException();
            var index = Lessons.FindIndex(item => item.Id == lessonId && item.PathId == pathId);
            if (index < 0) return Task.FromResult<WorkspaceLearningLesson?>(null);
            Lessons[index] = Lessons[index].WithTitle(title);
            return Task.FromResult<WorkspaceLearningLesson?>(Lessons[index]);
        }

        public Task<WorkspaceLearningLesson?> UpdateLessonTextAsync(string pathId, string lessonId, string? text,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BeforeTextPatch?.Invoke();
            BeforeTextPatch = null;
            if (!Paths.Contains(pathId)) throw new LearningPathNotFoundException();
            var index = Lessons.FindIndex(item => item.Id == lessonId && item.PathId == pathId);
            if (index < 0) return Task.FromResult<WorkspaceLearningLesson?>(null);
            Lessons[index] = Lessons[index].WithText(text);
            return Task.FromResult<WorkspaceLearningLesson?>(Lessons[index]);
        }

        public Task<WorkspaceLearningLesson?> UpdateLessonCompletionAsync(string pathId, string lessonId, bool isCompleted,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Paths.Contains(pathId)) throw new LearningPathNotFoundException();
            var index = Lessons.FindIndex(item => item.Id == lessonId && item.PathId == pathId);
            if (index < 0) return Task.FromResult<WorkspaceLearningLesson?>(null);
            Lessons[index] = Lessons[index].WithCompletion(isCompleted);
            return Task.FromResult<WorkspaceLearningLesson?>(Lessons[index]);
        }

        public Task<WorkspaceLearningLesson?> GetLessonAsync(string lessonId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Lessons.SingleOrDefault(item => item.Id == lessonId));
        }

        public Task<IReadOnlyList<WorkspaceLearningLesson>> ListLessonsAsync(string pathId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Paths.Contains(pathId)) throw new LearningPathNotFoundException();
            return Task.FromResult<IReadOnlyList<WorkspaceLearningLesson>>(Lessons.Where(item => item.PathId == pathId).ToArray());
        }
    }
}
