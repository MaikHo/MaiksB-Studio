using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class LearningExerciseOperationsTests
{
    [Fact]
    public async Task CreateReadAndListBindWorkspaceAndKeepMultilinePlainText()
    {
        var workspace = WorkspaceId.Create();
        var otherWorkspace = WorkspaceId.Create();
        var lesson = WorkspaceLearningLesson.Create(Guid.NewGuid().ToString("N"), "Lesson");
        var store = new MemoryExerciseStore(workspace.Value) { LessonId = lesson.Id };
        var operations = new LearningExerciseOperations();
        const string prompt = "First line\nSecond line\n<script>kept as text</script>";

        Assert.Equal(LearningExerciseOperationStatus.WorkspaceMismatch,
            (await operations.CreateAsync(otherWorkspace, store, lesson.Id, prompt)).Status);
        Assert.Empty(store.Exercises);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.CreateAsync(workspace, store, lesson.Id, " \n ")).Status);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.CreateAsync(workspace, store, "bad", prompt)).Status);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.CreateAsync(workspace, store, lesson.Id,
                new string('x', WorkspaceLearningExercise.MaximumTextLength + 1))).Status);

        var created = Assert.IsType<WorkspaceLearningExercise>(
            (await operations.CreateAsync(workspace, store, lesson.Id, $" {prompt} ", " Hint\nsecond ")).Exercise);
        Assert.Equal(prompt, created.Prompt);
        Assert.Equal("Hint\nsecond", created.SolutionHint);
        Assert.Equal(created, (await operations.GetAsync(workspace, store, created.Id)).Exercise);
        Assert.Equal(created, Assert.Single((await operations.ListAsync(workspace, store, lesson.Id)).Exercises));
        Assert.Equal(LearningExerciseOperationStatus.WorkspaceMismatch,
            (await operations.ListAsync(otherWorkspace, store, lesson.Id)).Status);
        Assert.Equal(LearningExerciseOperationStatus.LessonNotFound,
            (await operations.ListAsync(workspace, new MemoryExerciseStore(workspace.Value), lesson.Id)).Status);
        Assert.Equal(LearningExerciseOperationStatus.NotFound,
            (await operations.GetAsync(workspace, store, Guid.NewGuid().ToString("N"))).Status);
    }

    [Fact]
    public async Task CancellationBeforeStoreCallHasNoSideEffect()
    {
        var workspace = WorkspaceId.Create();
        var store = new MemoryExerciseStore(workspace.Value) { LessonId = Guid.NewGuid().ToString("N") };
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new LearningExerciseOperations().CreateAsync(workspace, store, store.LessonId, "Prompt", cancellationToken: cancelled.Token));
        Assert.Empty(store.Exercises);
    }

    [Fact]
    public async Task CreateReturnsTypedLessonLimitResultFromWorkspacePort()
    {
        var workspace = WorkspaceId.Create();
        var store = new MemoryExerciseStore(workspace.Value)
        {
            LessonId = Guid.NewGuid().ToString("N"),
            LimitReached = true
        };

        var result = await new LearningExerciseOperations().CreateAsync(workspace, store, store.LessonId, "Task");

        Assert.Equal(LearningExerciseOperationStatus.LessonLimitReached, result.Status);
        Assert.Null(result.Exercise);
        Assert.Empty(store.Exercises);
    }

    [Fact]
    public void StoredExerciseRejectsInvalidIdsAndBoundsButRetainsText()
    {
        var lessonId = Guid.NewGuid().ToString("N");
        var exercise = WorkspaceLearningExercise.Create(lessonId, "a\nb", "c\nd");
        Assert.True(WorkspaceLearningExercise.TryCreateStored(exercise.Id, lessonId, exercise.Prompt,
            exercise.SolutionHint, exercise.CreatedAtUtc.UtcTicks, out var restored));
        Assert.Equal(exercise, restored);
        Assert.False(WorkspaceLearningExercise.TryCreateStored(exercise.Id.ToUpperInvariant(), lessonId,
            exercise.Prompt, exercise.SolutionHint, exercise.CreatedAtUtc.UtcTicks, out _));
        Assert.False(WorkspaceLearningExercise.TryCreateStored(exercise.Id, lessonId, " ", null,
            exercise.CreatedAtUtc.UtcTicks, out _));
        Assert.False(WorkspaceLearningExercise.TryCreateStored(exercise.Id, lessonId, "x", null, long.MaxValue, out _));
    }

    private sealed class MemoryExerciseStore(string workspaceId) : IWorkspaceLearningExerciseStore
    {
        public string WorkspaceId => workspaceId;
        public string LessonId { get; set; } = string.Empty;
        public bool LimitReached { get; set; }
        public List<WorkspaceLearningExercise> Exercises { get; } = [];

        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (exercise.LessonId != LessonId) throw new LearningLessonNotFoundException();
            if (LimitReached) throw new LearningExerciseLimitReachedException();
            if (Exercises.Any(item => item.Id == exercise.Id)) throw new InvalidOperationException("Duplicate ID");
            Exercises.Add(exercise);
            return Task.CompletedTask;
        }

        public Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Exercises.SingleOrDefault(item => item.Id == exerciseId));
        }

        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (lessonId != LessonId) throw new LearningLessonNotFoundException();
            return Task.FromResult<IReadOnlyList<WorkspaceLearningExercise>>(
                Exercises.Where(item => item.LessonId == lessonId).ToArray());
        }
    }
}
