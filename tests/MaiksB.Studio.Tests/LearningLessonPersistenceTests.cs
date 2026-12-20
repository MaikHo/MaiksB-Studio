using System.Text.Json.Nodes;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningLessonPersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task LessonsPersistPerWorkspaceAndPathAndAreIncludedPassivelyInSnapshot()
    {
        var root = NewRoot();
        var snapshotRoot = NewRoot();
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstId);
            var second = await WorkspaceStore.OpenAsync(root, secondId);
            var firstLessons = (IWorkspaceLearningLessonStore)first;
            var secondLessons = (IWorkspaceLearningLessonStore)second;
            var firstPath = WorkspaceLearningPath.Create("Path one");
            var secondPath = WorkspaceLearningPath.Create("Path two");
            await first.CreateLearningPathAsync(firstPath);
            await first.CreateLearningPathAsync(secondPath);
            await second.CreateLearningPathAsync(firstPath);

            var operations = new LearningLessonOperations();
            var a = await operations.CreateAsync(firstId, firstLessons, firstPath.Id, "Same title", "Own text");
            var b = await operations.CreateAsync(firstId, firstLessons, firstPath.Id, "Same title");
            var c = await operations.CreateAsync(firstId, firstLessons, secondPath.Id, "Same title");
            Assert.Equal(LearningLessonOperationStatus.Completed, a.Status);
            Assert.Equal(LearningLessonOperationStatus.Completed, b.Status);
            Assert.NotEqual(a.Lesson!.Id, b.Lesson!.Id);
            Assert.Equal(secondPath.Id, c.Lesson!.PathId);

            Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
                (await operations.GetAsync(secondId, firstLessons, a.Lesson.Id)).Status);
            Assert.Empty((await operations.ListAsync(secondId, secondLessons, firstPath.Id)).Lessons);
            Assert.Equal(LearningLessonOperationStatus.PathNotFound,
                (await operations.ListAsync(firstId, firstLessons, Guid.NewGuid().ToString("N"))).Status);

            first = await WorkspaceStore.OpenAsync(root, firstId);
            firstLessons = (IWorkspaceLearningLessonStore)first;
            Assert.Equal(a.Lesson, await firstLessons.GetLessonAsync(a.Lesson.Id));
            Assert.Equal(new[] { a.Lesson.Id, b.Lesson.Id }.Order(StringComparer.Ordinal),
                (await firstLessons.ListLessonsAsync(firstPath.Id)).Select(item => item.Id).Order(StringComparer.Ordinal));
            Assert.Equal(c.Lesson, Assert.Single(await firstLessons.ListLessonsAsync(secondPath.Id)));

            var snapshotPath = Path.Combine(snapshotRoot, "lesson-snapshot.sqlite");
            var snapshot = await ((IWorkspaceSnapshotStore)first).CreateSnapshotAsync(firstId.Value, snapshotPath, CancellationToken.None);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshot.Status);
            using var connection = SqliteTestConnectionFactory.Open(snapshotPath, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
            command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{firstPath.Id}:{a.Lesson.Id}");
            Assert.Contains("Own text", (string)command.ExecuteScalar()!);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(snapshotRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MissingParentDuplicateIdentifierCancellationAndCorruptValuesFailClosed()
    {
        var root = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var capability = (IWorkspaceLearningLessonStore)store;
            var operations = new LearningLessonOperations();
            var path = WorkspaceLearningPath.Create("Existing");
            var absentPath = WorkspaceLearningPath.Create("Absent");
            await store.CreateLearningPathAsync(path);

            Assert.Equal(LearningLessonOperationStatus.PathNotFound,
                (await operations.CreateAsync(workspaceId, capability, absentPath.Id, "No parent")).Status);
            Assert.Empty(await capability.ListLessonsAsync(path.Id));

            var lesson = WorkspaceLearningLesson.Create(path.Id, "Unique title");
            await capability.CreateLessonAsync(lesson);
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => capability.CreateLessonAsync(lesson));
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    capability.CreateLessonAsync(WorkspaceLearningLesson.Create(path.Id, "Cancelled"), cancelled.Token));
            }
            Assert.Single(await capability.ListLessonsAsync(path.Id));

            SetLessonJson(store.WorkspaceFilePath, path.Id, lesson.Id, "{");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.GetLessonAsync(lesson.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.ListLessonsAsync(path.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ListUsesCreationTimeAndStableIdTieBreaker()
    {
        var root = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var capability = (IWorkspaceLearningLessonStore)store;
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var first = WorkspaceLearningLesson.Create(path.Id, "A");
            var second = WorkspaceLearningLesson.Create(path.Id, "B");
            await capability.CreateLessonAsync(first);
            await capability.CreateLessonAsync(second);
            SetLessonTimestamp(store.WorkspaceFilePath, path.Id, first.Id, 638000000000000000);
            SetLessonTimestamp(store.WorkspaceFilePath, path.Id, second.Id, 638000000000000000);

            var actual = await capability.ListLessonsAsync(path.Id);
            Assert.Equal(new[] { first.Id, second.Id }.Order(StringComparer.Ordinal), actual.Select(item => item.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void SetLessonJson(string databasePath, string pathId, string lessonId, string json)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{pathId}:{lessonId}");
        command.Parameters.AddWithValue("$value", json);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static void SetLessonTimestamp(string databasePath, string pathId, string lessonId, long ticks)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{pathId}:{lessonId}");
        var json = JsonNode.Parse((string)command.ExecuteScalar()!)!;
        json["CreatedAtUtcTicks"] = ticks;
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$value", json.ToJsonString());
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lessons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
