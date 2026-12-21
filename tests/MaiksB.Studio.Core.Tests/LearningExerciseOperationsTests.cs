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
    public async Task CreateRejectsUnpairedSurrogatesInPromptAndHintBeforeCallingStore()
    {
        var workspace = WorkspaceId.Create();
        var lessonId = Guid.NewGuid().ToString("N");
        var store = new MemoryExerciseStore(workspace.Value) { LessonId = lessonId };
        var operations = new LearningExerciseOperations();
        var invalidValues = new[] { string.Concat("A", '\uD800', "Z"), string.Concat("A", '\uDC00', "Z") };

        foreach (var invalid in invalidValues)
        {
            Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
                (await operations.CreateAsync(workspace, store, lessonId, invalid)).Status);
            Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
                (await operations.CreateAsync(workspace, store, lessonId, "Valid prompt", invalid)).Status);
        }

        Assert.Equal(0, store.CreateCalls);
        Assert.Empty(store.Exercises);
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
    public async Task EditValidatesWorkspaceAndInputBeforeCallingStoreAndReturnsTypedOutcomes()
    {
        var workspace = WorkspaceId.Create();
        var otherWorkspace = WorkspaceId.Create();
        var original = WorkspaceLearningExercise.Create(Guid.NewGuid().ToString("N"), "Before", "Hint");
        var store = new MemoryExerciseStore(workspace.Value) { LessonId = original.LessonId };
        store.Exercises.Add(original);
        var baseline = LearningExerciseEditBaseline.Capture(workspace, original);
        var operations = new LearningExerciseOperations();

        Assert.Equal(LearningExerciseOperationStatus.WorkspaceMismatch,
            (await operations.UpdateAsync(otherWorkspace, store, baseline, "After", null)).Status);
        Assert.Equal(LearningExerciseOperationStatus.WorkspaceMismatch,
            (await operations.UpdateAsync(workspace, store,
                baseline with { WorkspaceId = otherWorkspace.Value }, "After", null)).Status);
        Assert.Equal(0, store.EditCalls);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.UpdateAsync(workspace, store, baseline, "  ", null)).Status);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.UpdateAsync(workspace, store, baseline,
                new string('x', WorkspaceLearningExercise.MaximumTextLength + 1), null)).Status);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.UpdateAsync(workspace, store, baseline,
                string.Concat("A", '\uD800', "Z"), null)).Status);
        Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
            (await operations.UpdateAsync(workspace, store, baseline, "Prompt",
                string.Concat("H", '\uD800', "Z"))).Status);
        Assert.Equal(0, store.EditCalls);

        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                operations.UpdateAsync(workspace, store, baseline, "Cancelled", null, cancelled.Token));
        }
        Assert.Equal(0, store.EditCalls);

        var edited = await operations.UpdateAsync(workspace, store, baseline, " A😀Z ", "hint 😀");
        Assert.Equal(LearningExerciseOperationStatus.Completed, edited.Status);
        Assert.Equal(original.Id, edited.Exercise!.Id);
        Assert.Equal(original.LessonId, edited.Exercise.LessonId);
        Assert.Equal("A😀Z", edited.Exercise.Prompt);
        Assert.Equal("hint 😀", edited.Exercise.SolutionHint);
        Assert.Equal(1, store.EditCalls);
        Assert.Equal(LearningExerciseOperationStatus.Stale,
            (await operations.UpdateAsync(workspace, store, baseline, "Another", null)).Status);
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
        public int EditCalls { get; private set; }
        public int CreateCalls { get; private set; }
        public List<WorkspaceLearningExercise> Exercises { get; } = [];

        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateCalls++;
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

        public Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline,
            string prompt, string? solutionHint, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EditCalls++;
            var current = Exercises.SingleOrDefault(item => item.Id == baseline.ExerciseId);
            if (current is null) return Task.FromResult(new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.NotFound, null));
            if (current.LessonId != baseline.LessonId) return Task.FromResult(new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.LessonMismatch, null));
            if (current.Prompt != baseline.Prompt || current.SolutionHint != baseline.SolutionHint)
                return Task.FromResult(new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Stale, null));
            var updated = current.WithEditableText(prompt, solutionHint);
            Exercises[Exercises.IndexOf(current)] = updated;
            return Task.FromResult(new LearningExerciseEditStoreResult(LearningExerciseOperationStatus.Completed, updated));
        }
    }
}
