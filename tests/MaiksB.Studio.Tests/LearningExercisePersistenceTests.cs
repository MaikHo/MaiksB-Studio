using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningExercisePersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CreateRejectsUnpairedSurrogatesAndRoundTripsValidScalarsWithoutChangingNeighbors()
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
            var operations = new LearningExerciseOperations();
            var neighbor = WorkspaceLearningExercise.Create(lesson.Id, "Neighbor stays", "Neighbor hint");
            await exercises.CreateExerciseAsync(neighbor);
            var initialRows = await exercises.ListExercisesAsync(lesson.Id);

            foreach (var invalid in new[] { string.Concat("A", '\uD800', "Z"), string.Concat("A", '\uDC00', "Z") })
            {
                Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
                    (await operations.CreateAsync(workspace, exercises, lesson.Id, invalid)).Status);
                Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
                    (await operations.CreateAsync(workspace, exercises, lesson.Id, "Valid prompt", invalid)).Status);
            }
            Assert.Equal(initialRows, await exercises.ListExercisesAsync(lesson.Id));

            Assert.True(WorkspaceLearningExercise.TryCreateStored(Guid.NewGuid().ToString("N"), lesson.Id,
                string.Concat("direct ", '\uD800'), null, DateTimeOffset.UtcNow.UtcTicks, out var synthetic));
            await Assert.ThrowsAsync<ArgumentException>(() => exercises.CreateExerciseAsync(synthetic!));
            Assert.Equal(initialRows, await exercises.ListExercisesAsync(lesson.Id));

            const string validPrompt = "  Pair 😀 and literal �  ";
            const string validHint = "  hint 😀 and literal �  ";
            var created = Assert.IsType<WorkspaceLearningExercise>((await operations.CreateAsync(workspace,
                exercises, lesson.Id, validPrompt, validHint)).Exercise);
            Assert.Equal("Pair 😀 and literal �", created.Prompt);
            Assert.Equal("hint 😀 and literal �", created.SolutionHint);

            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            var reopenedExercises = (IWorkspaceLearningExerciseStore)reopened;
            Assert.Equal(created, await reopenedExercises.GetExerciseAsync(created.Id));
            Assert.Equal(neighbor, await reopenedExercises.GetExerciseAsync(neighbor.Id));
            Assert.Collection(await reopenedExercises.ListExercisesAsync(lesson.Id), _ => { }, _ => { });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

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
            var baseline = LearningExerciseEditBaseline.Capture(workspace, exercise);
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => new LearningExerciseOperations().UpdateAsync(
                workspace, exercises, baseline, "Must not rewrite", null));
            using var readOnly = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath, SqliteOpenMode.ReadOnly);
            using var readCorrupt = readOnly.CreateCommand();
            readCorrupt.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
            readCorrupt.Parameters.AddWithValue("$key", $"learning.exercise.v1:{exercise.Id}");
            Assert.Equal("{", (string)readCorrupt.ExecuteScalar()!);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EditUpdatesOnlyTheBoundExerciseAndPreservesUnknownJsonAndImmutableFields()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var otherWorkspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var otherStore = await WorkspaceStore.OpenAsync(root, otherWorkspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            await otherStore.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            await store.CreateLessonAsync(lesson);
            await otherStore.CreateLessonAsync(lesson);
            var exercises = (IWorkspaceLearningExerciseStore)store;
            var otherExercises = (IWorkspaceLearningExerciseStore)otherStore;
            var target = WorkspaceLearningExercise.Create(lesson.Id, "Original prompt", "Original hint");
            var neighbor = WorkspaceLearningExercise.Create(lesson.Id, "Neighbor", "Neighbor hint");
            var otherWorkspaceExercise = WorkspaceLearningExercise.Create(lesson.Id, "Other workspace", "Hint");
            await exercises.CreateExerciseAsync(target);
            await exercises.CreateExerciseAsync(neighbor);
            await otherExercises.CreateExerciseAsync(otherWorkspaceExercise);
            var expected = LearningExerciseEditBaseline.Capture(workspace, target);
            var raw = GetExerciseJson(store.WorkspaceFilePath, target.Id);
            var node = System.Text.Json.Nodes.JsonNode.Parse(raw)!.AsObject();
            node["FutureField"] = new System.Text.Json.Nodes.JsonObject
            {
                ["nested"] = new System.Text.Json.Nodes.JsonArray(7, "unchanged", null)
            };
            SetExerciseJson(store.WorkspaceFilePath, target.Id, node.ToJsonString());

            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LearningExerciseOperations().UpdateAsync(
                    workspace, exercises, expected, "Cancelled edit", null, cancelled.Token));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exercises.UpdateExerciseAsync(
                    expected, "Cancelled adapter edit", null, cancelled.Token));
            }
            Assert.Equal("Original prompt", (await exercises.GetExerciseAsync(target.Id))!.Prompt);

            var result = await new LearningExerciseOperations().UpdateAsync(workspace, exercises, expected,
                "  Updated prompt\nSecond line  ", null);
            Assert.Equal(LearningExerciseOperationStatus.Completed, result.Status);
            var updated = Assert.IsType<WorkspaceLearningExercise>(result.Exercise);
            Assert.Equal(target.Id, updated.Id);
            Assert.Equal(target.LessonId, updated.LessonId);
            Assert.Equal(target.CreatedAtUtc, updated.CreatedAtUtc);
            Assert.Equal("Updated prompt\nSecond line", updated.Prompt);
            Assert.Null(updated.SolutionHint);
            Assert.Equal(neighbor, await exercises.GetExerciseAsync(neighbor.Id));
            Assert.Equal(otherWorkspaceExercise, await otherExercises.GetExerciseAsync(otherWorkspaceExercise.Id));

            var savedJson = GetExerciseJson(store.WorkspaceFilePath, target.Id);
            var savedNode = System.Text.Json.Nodes.JsonNode.Parse(savedJson)!.AsObject();
            Assert.Equal("unchanged", savedNode["FutureField"]!["nested"]![1]!.GetValue<string>());
            Assert.Equal(7, savedNode["FutureField"]!["nested"]![0]!.GetValue<int>());
            var adapterBaseline = LearningExerciseEditBaseline.Capture(workspace, updated);
            var beforeInvalidAdapterEdits = GetExerciseJson(store.WorkspaceFilePath, target.Id);
            Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
                (await exercises.UpdateExerciseAsync(adapterBaseline, string.Concat("A", '\uD800', "Z"), null)).Status);
            Assert.Equal(LearningExerciseOperationStatus.InvalidExercise,
                (await exercises.UpdateExerciseAsync(adapterBaseline, "Valid prompt",
                    string.Concat("H", '\uD800', "Z"))).Status);
            Assert.Equal(beforeInvalidAdapterEdits, GetExerciseJson(store.WorkspaceFilePath, target.Id));
            var nonBmpEdit = await exercises.UpdateExerciseAsync(adapterBaseline, "A😀Z", "hint 😀");
            Assert.Equal(LearningExerciseOperationStatus.Completed, nonBmpEdit.Status);
            Assert.Equal("A😀Z", nonBmpEdit.Exercise!.Prompt);
            Assert.Equal("hint 😀", nonBmpEdit.Exercise.SolutionHint);
            var reopened = await WorkspaceStore.OpenAsync(root, workspace);
            var afterReopen = await ((IWorkspaceLearningExerciseStore)reopened).GetExerciseAsync(target.Id);
            Assert.Equal("A😀Z", afterReopen!.Prompt);
            Assert.Equal("hint 😀", afterReopen.SolutionHint);
            Assert.Equal(updated.Id, afterReopen.Id);
            Assert.Equal(updated.CreatedAtUtc, afterReopen.CreatedAtUtc);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DuplicateJsonPropertiesReturnSanitizedDatabaseErrorAndKeepOriginalBytes()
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
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Before", "Hint");
            await exercises.CreateExerciseAsync(exercise);

            var ordinaryJson = GetExerciseJson(store.WorkspaceFilePath, exercise.Id);
            var duplicatedJson = ordinaryJson.Replace("\"Prompt\":\"Before\"",
                "\"Prompt\":\"Before\",\"Prompt\":\"Before\"", StringComparison.Ordinal)
                .Replace("\"CreatedAtUtcTicks\"", "\"SensitiveFieldName\":\"sensitive-marker\",\"CreatedAtUtcTicks\"",
                    StringComparison.Ordinal);
            Assert.NotEqual(ordinaryJson, duplicatedJson);
            SetExerciseJson(store.WorkspaceFilePath, exercise.Id, duplicatedJson);
            var baseline = LearningExerciseEditBaseline.Capture(workspace, exercise);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                new LearningExerciseOperations().UpdateAsync(workspace, exercises, baseline, "After", null));

            Assert.DoesNotContain("SensitiveFieldName", error.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("sensitive-marker", error.ToString(), StringComparison.Ordinal);
            Assert.Equal(duplicatedJson, GetExerciseJson(store.WorkspaceFilePath, exercise.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EditRejectsWrongParentMissingExerciseAndConcurrentStaleBaselines()
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var wrongLesson = WorkspaceLearningLesson.Create(path.Id, "Wrong parent");
            await store.CreateLessonAsync(lesson);
            await store.CreateLessonAsync(wrongLesson);
            var exercises = (IWorkspaceLearningExerciseStore)store;
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Before", "Hint");
            await exercises.CreateExerciseAsync(exercise);
            var operations = new LearningExerciseOperations();
            Assert.Equal(LearningExerciseOperationStatus.LessonMismatch,
                (await operations.UpdateAsync(workspace, exercises,
                    LearningExerciseEditBaseline.Capture(workspace, exercise) with { LessonId = wrongLesson.Id },
                    "Wrong parent edit", null)).Status);
            var missing = LearningExerciseEditBaseline.Capture(workspace, exercise) with
            {
                ExerciseId = Guid.NewGuid().ToString("N")
            };
            Assert.Equal(LearningExerciseOperationStatus.NotFound,
                (await operations.UpdateAsync(workspace, exercises, missing, "Missing edit", null)).Status);

            var baseline = LearningExerciseEditBaseline.Capture(workspace, exercise);
            var contenders = await Task.WhenAll(
                operations.UpdateAsync(workspace, exercises, baseline, "Winner A", null),
                operations.UpdateAsync(workspace, exercises, baseline, "Winner B", "Hint B"));
            Assert.Single(contenders, item => item.Status == LearningExerciseOperationStatus.Completed);
            Assert.Single(contenders, item => item.Status == LearningExerciseOperationStatus.Stale);
            var saved = await exercises.GetExerciseAsync(exercise.Id);
            Assert.Contains(saved!.Prompt, new[] { "Winner A", "Winner B" });
            Assert.Equal(saved.Prompt == "Winner B" ? "Hint B" : null, saved.SolutionHint);
            DeleteLessonJson(store.WorkspaceFilePath, lesson.Id);
            var currentBaseline = LearningExerciseEditBaseline.Capture(workspace, saved);
            Assert.Equal(LearningExerciseOperationStatus.LessonNotFound,
                (await operations.UpdateAsync(workspace, exercises, currentBaseline, "No parent", null)).Status);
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

    private static string GetExerciseJson(string databasePath, string exerciseId)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.exercise.v1:{exerciseId}");
        return (string)command.ExecuteScalar()!;
    }

    private static void DeleteLessonJson(string databasePath, string lessonId)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{lessonId}");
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
