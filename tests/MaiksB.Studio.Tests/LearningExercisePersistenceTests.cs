using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningExercisePersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExercisesAreWorkspaceBoundDurableOrderedAndLeaveLessonStateUntouched()
    {
        var root = NewRoot();
        try
        {
            var firstWorkspace = WorkspaceId.Create();
            var secondWorkspace = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstWorkspace);
            var second = await WorkspaceStore.OpenAsync(root, secondWorkspace);
            var firstExercises = (IWorkspaceLearningExerciseStore)first;
            var secondExercises = (IWorkspaceLearningExerciseStore)second;
            var path = WorkspaceLearningPath.Create("Path");
            await first.CreateLearningPathAsync(path);
            await second.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Parent", "lesson body\nsecond line");
            await first.CreateLessonAsync(lesson);
            var lessonStore = (IWorkspaceLearningLessonStore)first;
            var markedComplete = await new LearningLessonOperations().SetCompletionAsync(firstWorkspace,
                lessonStore, lesson.PathId, lesson.Id, true);
            Assert.True(markedComplete.Lesson!.IsCompleted);
            Assert.True(WorkspaceLearningLesson.TryCreateStored(lesson.Id, lesson.PathId, "Same local parent ID", "other",
                lesson.CreatedAtUtc.UtcTicks, out var secondLesson));
            // Same lesson ID is independently stored under the other workspace's own authoritative values table.
            await second.CreateLessonAsync(Assert.IsType<WorkspaceLearningLesson>(secondLesson));

            var operations = new LearningExerciseOperations();
            const string prompt = "Line one\nLine two";
            Assert.Empty(await firstExercises.ListExercisesAsync(lesson.Id));
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.CreateAsync(firstWorkspace,
                    firstExercises, lesson.Id, prompt, cancellationToken: cancelled.Token));
            }
            Assert.Empty(await firstExercises.ListExercisesAsync(lesson.Id));
            var firstResult = await operations.CreateAsync(firstWorkspace, firstExercises, lesson.Id, prompt, "Hint\nline two");
            var firstAgainResult = await operations.CreateAsync(firstWorkspace, firstExercises, lesson.Id, prompt);
            var secondResult = await operations.CreateAsync(secondWorkspace, secondExercises, lesson.Id, prompt);
            var firstExercise = Assert.IsType<WorkspaceLearningExercise>(firstResult.Exercise);
            var firstAgainExercise = Assert.IsType<WorkspaceLearningExercise>(firstAgainResult.Exercise);
            var secondExercise = Assert.IsType<WorkspaceLearningExercise>(secondResult.Exercise);
            Assert.NotEqual(firstExercise.Id, secondExercise.Id);
            Assert.NotEqual(firstExercise.Id, firstAgainExercise.Id);
            Assert.Equal(prompt, firstExercise.Prompt);
            Assert.Equal("Hint\nline two", firstExercise.SolutionHint);
            Assert.Equal("Same local parent ID", (await second.GetLessonAsync(lesson.Id))!.Title);
            Assert.Equal("Parent", (await first.GetLessonAsync(lesson.Id))!.Title);
            Assert.Equal(secondExercise, (await operations.GetAsync(secondWorkspace, secondExercises, secondExercise.Id)).Exercise);
            Assert.Equal(LearningExerciseOperationStatus.WorkspaceMismatch,
                (await operations.GetAsync(secondWorkspace, firstExercises, firstExercise.Id)).Status);

            Assert.Equal(LearningExerciseOperationStatus.LessonNotFound,
                (await operations.CreateAsync(firstWorkspace, firstExercises, Guid.NewGuid().ToString("N"), "No parent")).Status);
            Assert.Equal(LearningExerciseOperationStatus.LessonNotFound,
                (await operations.ListAsync(firstWorkspace, firstExercises, Guid.NewGuid().ToString("N"))).Status);
            Assert.Collection(await firstExercises.ListExercisesAsync(lesson.Id), _ => { }, _ => { });

            Assert.True(WorkspaceLearningExercise.TryCreateStored(firstExercise.Id, lesson.Id,
                "Overwrite attempt", null, firstExercise.CreatedAtUtc.UtcTicks, out var duplicate));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => firstExercises.CreateExerciseAsync(duplicate!));
            Assert.Equal(prompt, (await firstExercises.GetExerciseAsync(firstExercise.Id))!.Prompt);

            var reloaded = await WorkspaceStore.OpenAsync(root, firstWorkspace);
            var reopenedExercises = (IWorkspaceLearningExerciseStore)reloaded;
            Assert.Equal(firstExercise, await reopenedExercises.GetExerciseAsync(firstExercise.Id));
            var listed = await reopenedExercises.ListExercisesAsync(lesson.Id);
            Assert.Equal(listed.OrderBy(item => item.CreatedAtUtc.UtcTicks).ThenBy(item => item.Id, StringComparer.Ordinal), listed);
            Assert.Collection(listed, _ => { }, _ => { });
            Assert.Equal("lesson body\nsecond line", (await reloaded.GetLessonAsync(lesson.Id))!.Text);
            Assert.True((await reloaded.GetLessonAsync(lesson.Id))!.IsCompleted);
            Assert.Equal(firstExercise.Id, (await reopenedExercises.GetExerciseAsync(firstExercise.Id))!.Id);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CorruptExerciseIsReportedRatherThanHiddenAsMissing()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await store.CreateLessonAsync(lesson);
            var exercises = (IWorkspaceLearningExerciseStore)store;
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Persisted task");
            await exercises.CreateExerciseAsync(exercise);
            SetExerciseJson(store.WorkspaceFilePath, exercise.Id, "{");

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => exercises.GetExerciseAsync(exercise.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await exercises.ListExercisesAsync(lesson.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CorruptParentLessonRejectsCreateWithoutWritingAnExercise()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await store.CreateLessonAsync(lesson);
            var exercises = (IWorkspaceLearningExerciseStore)store;
            SetLessonJson(store.WorkspaceFilePath, lesson.Id, "{");

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                exercises.CreateExerciseAsync(WorkspaceLearningExercise.Create(lesson.Id, "Must not persist")));
            using var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM workspace_values WHERE substr(key,1,length('learning.exercise.v1:'))='learning.exercise.v1:';";
            Assert.Equal(0L, (long)command.ExecuteScalar()!);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task LessonExerciseLimitIsAtomicPerLessonAndKeepsAllTwoHundredReadable()
    {
        var root = NewRoot();
        try
        {
            var firstWorkspace = WorkspaceId.Create();
            var secondWorkspace = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstWorkspace);
            var second = await WorkspaceStore.OpenAsync(root, secondWorkspace);
            var path = WorkspaceLearningPath.Create("Path");
            await first.CreateLearningPathAsync(path);
            await second.CreateLearningPathAsync(path);
            var targetLesson = WorkspaceLearningLesson.Create(path.Id, "Target");
            var otherLesson = WorkspaceLearningLesson.Create(path.Id, "Other");
            await first.CreateLessonAsync(targetLesson);
            await first.CreateLessonAsync(otherLesson);
            Assert.True(WorkspaceLearningLesson.TryCreateStored(targetLesson.Id, targetLesson.PathId, "Separate workspace",
                null, targetLesson.CreatedAtUtc.UtcTicks, out var secondTarget));
            await second.CreateLessonAsync(secondTarget!);

            var firstExercises = (IWorkspaceLearningExerciseStore)first;
            var secondExercises = (IWorkspaceLearningExerciseStore)second;
            var operations = new LearningExerciseOperations();
            var expected = new List<WorkspaceLearningExercise>();
            for (var index = 0; index < WorkspaceLearningExercise.MaximumPerLesson - 1; index++)
            {
                var result = await operations.CreateAsync(firstWorkspace, firstExercises, targetLesson.Id, $"Task {index}");
                Assert.Equal(LearningExerciseOperationStatus.Completed, result.Status);
                expected.Add(Assert.IsType<WorkspaceLearningExercise>(result.Exercise));
            }

            // Entries attached to another lesson or the same local lesson ID in another workspace do not count.
            await firstExercises.CreateExerciseAsync(WorkspaceLearningExercise.Create(otherLesson.Id, "Other lesson task"));
            Assert.Equal(LearningExerciseOperationStatus.Completed,
                (await operations.CreateAsync(secondWorkspace, secondExercises, targetLesson.Id, "Other workspace task")).Status);

            var contenders = await Task.WhenAll(
                operations.CreateAsync(firstWorkspace, firstExercises, targetLesson.Id, "Final slot A"),
                operations.CreateAsync(firstWorkspace, firstExercises, targetLesson.Id, "Final slot B"));
            Assert.Single(contenders, item => item.Status == LearningExerciseOperationStatus.Completed);
            Assert.Single(contenders, item => item.Status == LearningExerciseOperationStatus.LessonLimitReached);
            expected.Add(Assert.IsType<WorkspaceLearningExercise>(Assert.Single(contenders,
                item => item.Status == LearningExerciseOperationStatus.Completed).Exercise));

            Assert.Equal(LearningExerciseOperationStatus.LessonLimitReached,
                (await operations.CreateAsync(firstWorkspace, firstExercises, targetLesson.Id, "Rejected 201st task")).Status);
            var expectedIds = expected.OrderBy(item => item.CreatedAtUtc.UtcTicks)
                .ThenBy(item => item.Id, StringComparer.Ordinal).Select(item => item.Id).ToArray();
            Assert.Equal(expectedIds, (await firstExercises.ListExercisesAsync(targetLesson.Id)).Select(item => item.Id));
            Assert.Equal("Other workspace task", Assert.Single(await secondExercises.ListExercisesAsync(targetLesson.Id)).Prompt);
            Assert.Equal("Other lesson task", Assert.Single(await firstExercises.ListExercisesAsync(otherLesson.Id)).Prompt);

            var reopened = await WorkspaceStore.OpenAsync(root, firstWorkspace);
            var reopenedExercises = (IWorkspaceLearningExerciseStore)reopened;
            var afterReopen = await reopenedExercises.ListExercisesAsync(targetLesson.Id);
            Assert.Equal(expectedIds, afterReopen.Select(item => item.Id));
            foreach (var item in afterReopen)
                Assert.Equal(item, await reopenedExercises.GetExerciseAsync(item.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void SetExerciseJson(string databasePath, string exerciseId, string json)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.exercise.v1:{exerciseId}");
        command.Parameters.AddWithValue("$value", json);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static void SetLessonJson(string databasePath, string lessonId, string json)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{lessonId}");
        command.Parameters.AddWithValue("$value", json);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-exercises-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
