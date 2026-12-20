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

    private sealed class MemoryLessonStore(string workspaceId) : IWorkspaceLearningLessonStore
    {
        public string WorkspaceId => workspaceId;
        public List<WorkspaceLearningLesson> Lessons { get; } = [];
        public HashSet<string> Paths { get; } = [];

        public Task CreateLessonAsync(WorkspaceLearningLesson lesson, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Paths.Contains(lesson.PathId)) throw new LearningPathNotFoundException();
            if (Lessons.Any(item => item.Id == lesson.Id)) throw new InvalidOperationException("duplicate id");
            Lessons.Add(lesson);
            return Task.CompletedTask;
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
