using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class WorkspaceLearningExerciseAttemptTests
{
    [Fact]
    public void CreateCapturesExplicitOutcomeAndCallerChosenUtcTimesWithoutScheduling()
    {
        var workspace = WorkspaceId.Create();
        var lesson = WorkspaceLearningLesson.Create(Guid.NewGuid().ToString("N"), "Lesson");
        var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Prompt");
        var attemptedAt = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var nextReviewAt = attemptedAt.AddDays(3);

        var attempt = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            LearningExerciseAttemptOutcome.Incorrect, attemptedAt, nextReviewAt);

        Assert.Matches("^[0-9a-f]{32}$", attempt.Id);
        Assert.Equal(workspace.Value, attempt.WorkspaceId);
        Assert.Equal(lesson.Id, attempt.LessonId);
        Assert.Equal(exercise.Id, attempt.ExerciseId);
        Assert.Equal(LearningExerciseAttemptOutcome.Incorrect, attempt.Outcome);
        Assert.Equal(attemptedAt, attempt.AttemptedAtUtc);
        Assert.Equal(nextReviewAt, attempt.NextReviewAtUtc);
        Assert.Null(WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            LearningExerciseAttemptOutcome.Unanswered, attemptedAt).NextReviewAtUtc);
    }

    [Fact]
    public void CreateRejectsInvalidWorkspaceOutcomeAndNonUtcOrEarlierReviewTimes()
    {
        var workspace = WorkspaceId.Create();
        var exercise = WorkspaceLearningExercise.Create(Guid.NewGuid().ToString("N"), "Prompt");
        var utc = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        Assert.Throws<ArgumentException>(() => WorkspaceLearningExerciseAttempt.Create(default, exercise,
            LearningExerciseAttemptOutcome.Correct, utc));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            (LearningExerciseAttemptOutcome)999, utc));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            LearningExerciseAttemptOutcome.Correct, utc.ToOffset(TimeSpan.FromHours(1))));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            LearningExerciseAttemptOutcome.Correct, utc, utc.AddTicks(-1)));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            LearningExerciseAttemptOutcome.Correct, utc,
            utc.AddDays(1).ToOffset(TimeSpan.FromHours(1))));
    }

    [Fact]
    public void StoredAttemptRequiresCanonicalIdentitiesValidOutcomeAndChronologicalTimes()
    {
        var workspace = WorkspaceId.Create();
        var lessonId = Guid.NewGuid().ToString("N");
        var exerciseId = Guid.NewGuid().ToString("N");
        var id = Guid.NewGuid().ToString("N");
        var attemptedAt = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var nextReviewAt = attemptedAt.AddDays(1);

        Assert.True(WorkspaceLearningExerciseAttempt.TryCreateStored(id, workspace.Value, lessonId, exerciseId,
            LearningExerciseAttemptOutcome.Correct, attemptedAt.UtcTicks, nextReviewAt.UtcTicks, out var restored));
        Assert.Equal(id, restored!.Id);
        Assert.Equal(workspace.Value, restored.WorkspaceId);
        Assert.Equal(lessonId, restored.LessonId);
        Assert.Equal(exerciseId, restored.ExerciseId);
        Assert.Equal(attemptedAt, restored.AttemptedAtUtc);
        Assert.Equal(nextReviewAt, restored.NextReviewAtUtc);

        Assert.False(WorkspaceLearningExerciseAttempt.TryCreateStored(id.ToUpperInvariant(), workspace.Value,
            lessonId, exerciseId, LearningExerciseAttemptOutcome.Correct, attemptedAt.UtcTicks, null, out _));
        Assert.False(WorkspaceLearningExerciseAttempt.TryCreateStored(id, "bad", lessonId, exerciseId,
            LearningExerciseAttemptOutcome.Correct, attemptedAt.UtcTicks, null, out _));
        Assert.False(WorkspaceLearningExerciseAttempt.TryCreateStored(id, workspace.Value, lessonId, "bad",
            LearningExerciseAttemptOutcome.Correct, attemptedAt.UtcTicks, null, out _));
        Assert.False(WorkspaceLearningExerciseAttempt.TryCreateStored(id, workspace.Value, lessonId, exerciseId,
            (LearningExerciseAttemptOutcome)999, attemptedAt.UtcTicks, null, out _));
        Assert.False(WorkspaceLearningExerciseAttempt.TryCreateStored(id, workspace.Value, lessonId, exerciseId,
            LearningExerciseAttemptOutcome.Correct, long.MaxValue, null, out _));
        Assert.False(WorkspaceLearningExerciseAttempt.TryCreateStored(id, workspace.Value, lessonId, exerciseId,
            LearningExerciseAttemptOutcome.Correct, attemptedAt.UtcTicks, attemptedAt.UtcTicks - 1, out _));
    }

    [Fact]
    public async Task RecordUseCaseReadsExerciseThroughMatchingWorkspaceCapabilityAndReturnsOnlyAnInMemoryValue()
    {
        var workspace = WorkspaceId.Create();
        var otherWorkspace = WorkspaceId.Create();
        var exercise = WorkspaceLearningExercise.Create(Guid.NewGuid().ToString("N"), "Prompt");
        var store = new MemoryExerciseStore(workspace.Value) { Exercise = exercise };
        var operations = new LearningExerciseAttemptOperations();
        var attemptedAt = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        var mismatch = await operations.RecordAsync(otherWorkspace, store, exercise.Id,
            LearningExerciseAttemptOutcome.Correct, attemptedAt);
        Assert.Equal(LearningExerciseAttemptRecordStatus.WorkspaceMismatch, mismatch.Status);
        Assert.Equal(0, store.ReadCalls);

        var missing = await operations.RecordAsync(workspace, store, Guid.NewGuid().ToString("N"),
            LearningExerciseAttemptOutcome.Correct, attemptedAt);
        Assert.Equal(LearningExerciseAttemptRecordStatus.ExerciseNotFound, missing.Status);

        var invalid = await operations.RecordAsync(workspace, store, exercise.Id,
            LearningExerciseAttemptOutcome.Correct, attemptedAt, attemptedAt.AddTicks(-1));
        Assert.Equal(LearningExerciseAttemptRecordStatus.InvalidAttempt, invalid.Status);
        Assert.Null(invalid.Attempt);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.RecordAsync(workspace, store,
            exercise.Id, LearningExerciseAttemptOutcome.Correct, attemptedAt, cancellationToken: cancelled.Token));

        var recorded = await operations.RecordAsync(workspace, store, exercise.Id,
            LearningExerciseAttemptOutcome.Unanswered, attemptedAt);
        Assert.Equal(LearningExerciseAttemptRecordStatus.Completed, recorded.Status);
        Assert.Equal(workspace.Value, recorded.Attempt!.WorkspaceId);
        Assert.Equal(exercise.LessonId, recorded.Attempt.LessonId);
        Assert.Equal(exercise.Id, recorded.Attempt.ExerciseId);
        Assert.Equal(LearningExerciseAttemptOutcome.Unanswered, recorded.Attempt.Outcome);
    }

    [Fact]
    public async Task RecordUseCaseRejectsLateExerciseReadAfterCancellationEvenWhenStoreIgnoresToken()
    {
        var workspace = WorkspaceId.Create();
        var exercise = WorkspaceLearningExercise.Create(Guid.NewGuid().ToString("N"), "Prompt");
        var preCancelledStore = new MemoryExerciseStore(workspace.Value) { Exercise = exercise };
        using (var alreadyCancelled = new CancellationTokenSource())
        {
            alreadyCancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new LearningExerciseAttemptOperations().RecordAsync(workspace, preCancelledStore, exercise.Id,
                    LearningExerciseAttemptOutcome.Correct,
                    new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero),
                    cancellationToken: alreadyCancelled.Token));
        }
        Assert.Equal(0, preCancelledStore.ReadCalls);

        var store = new MemoryExerciseStore(workspace.Value)
        {
            Exercise = exercise,
            ReadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            ReadRelease = new TaskCompletionSource<WorkspaceLearningExercise?>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        using var cancelled = new CancellationTokenSource();
        var recording = new LearningExerciseAttemptOperations().RecordAsync(workspace, store, exercise.Id,
            LearningExerciseAttemptOutcome.Correct,
            new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero), cancellationToken: cancelled.Token);

        await store.ReadEntered!.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancelled.Cancel();
        store.ReadRelease!.SetResult(exercise);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => recording);
        Assert.Equal(1, store.ReadCalls);
    }

    [Fact]
    public async Task PersistUseCaseRequiresMatchingWorkspaceAndDelegatesOneValidAttempt()
    {
        var workspace = WorkspaceId.Create();
        var otherWorkspace = WorkspaceId.Create();
        var exercise = WorkspaceLearningExercise.Create(Guid.NewGuid().ToString("N"), "Prompt");
        var attempt = WorkspaceLearningExerciseAttempt.Create(workspace, exercise,
            LearningExerciseAttemptOutcome.Correct,
            new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
        var store = new MemoryAttemptStore(workspace.Value);
        var operations = new LearningExerciseAttemptOperations();

        Assert.Equal(LearningExerciseAttemptWriteStatus.WorkspaceMismatch,
            (await operations.PersistAsync(otherWorkspace, store, attempt)).Status);
        Assert.Equal(0, store.CreateCalls);
        Assert.Equal(LearningExerciseAttemptWriteStatus.WorkspaceMismatch,
            (await operations.PersistAsync(workspace, new MemoryAttemptStore(otherWorkspace.Value), attempt)).Status);
        Assert.Equal(0, store.CreateCalls);

        var persisted = await operations.PersistAsync(workspace, store, attempt);
        Assert.Equal(LearningExerciseAttemptWriteStatus.Completed, persisted.Status);
        Assert.Equal(attempt, persisted.Attempt);
        Assert.Equal(1, store.CreateCalls);
    }

    private sealed class MemoryAttemptStore(string workspaceId) : IWorkspaceLearningExerciseAttemptStore
    {
        public string WorkspaceId => workspaceId;
        public int CreateCalls { get; private set; }

        public Task<LearningExerciseAttemptWriteResult> CreateAsync(WorkspaceLearningExerciseAttempt attempt,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateCalls++;
            return Task.FromResult(new LearningExerciseAttemptWriteResult(
                LearningExerciseAttemptWriteStatus.Completed, attempt));
        }

        public Task<LearningExerciseAttemptListResult> ListAsync(string lessonId, string exerciseId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class MemoryExerciseStore(string workspaceId) : IWorkspaceLearningExerciseStore
    {
        public string WorkspaceId => workspaceId;
        public WorkspaceLearningExercise? Exercise { get; init; }
        public TaskCompletionSource? ReadEntered { get; init; }
        public TaskCompletionSource<WorkspaceLearningExercise?>? ReadRelease { get; init; }
        public int ReadCalls { get; private set; }

        public async Task<WorkspaceLearningExercise?> GetExerciseAsync(string exerciseId,
            CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            if (ReadRelease is not null)
            {
                ReadEntered!.TrySetResult();
                return await ReadRelease.Task;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Exercise?.Id == exerciseId ? Exercise : null;
        }

        public Task CreateExerciseAsync(WorkspaceLearningExercise exercise,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkspaceLearningExercise>> ListExercisesAsync(string lessonId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<LearningExerciseEditStoreResult> UpdateExerciseAsync(LearningExerciseEditBaseline baseline,
            string prompt, string? solutionHint, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
