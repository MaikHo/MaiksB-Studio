using System.Text.Json.Nodes;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningLessonPersistenceTests
{
    [Fact]
    public async Task CompletionPatchPreservesLessonJsonAndWorkspaceIsolationAcrossReopen()
    {
        var root = NewRoot();
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstId);
            var second = await WorkspaceStore.OpenAsync(root, secondId);
            var path = WorkspaceLearningPath.Create("Path");
            await first.CreateLearningPathAsync(path);
            await second.CreateLearningPathAsync(path);
            var lessons = (IWorkspaceLearningLessonStore)first;
            var otherLessons = (IWorkspaceLearningLessonStore)second;
            var operations = new LearningLessonOperations();
            var created = Assert.IsType<WorkspaceLearningLesson>((await operations.CreateAsync(firstId, lessons,
                path.Id, "Unchanged title", "Unchanged text")).Lesson);
            Assert.True(WorkspaceLearningLesson.TryCreateStored(created.Id, path.Id, "Second workspace copy", null,
                created.CreatedAtUtc.UtcTicks, out var secondWorkspaceLesson));
            await otherLessons.CreateLessonAsync(Assert.IsType<WorkspaceLearningLesson>(secondWorkspaceLesson));
            var before = ReadLessonJson(first.WorkspaceFilePath, created.Id);
            SetLessonJson(first.WorkspaceFilePath, created.Id,
                before[..^1] + ",\"UnknownField\":{\"kept\":true}}\n");

            Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
                (await operations.SetCompletionAsync(secondId, lessons, path.Id, created.Id, true)).Status);
            Assert.Equal(LearningLessonOperationStatus.PathNotFound,
                (await operations.SetCompletionAsync(firstId, lessons, Guid.NewGuid().ToString("N"), created.Id, true)).Status);
            var completed = await operations.SetCompletionAsync(firstId, lessons, path.Id, created.Id, true);
            Assert.Equal(LearningLessonOperationStatus.Completed, completed.Status);
            Assert.True(completed.Lesson!.IsCompleted);
            using (var json = System.Text.Json.JsonDocument.Parse(ReadLessonJson(first.WorkspaceFilePath, created.Id)))
            {
                var rootElement = json.RootElement;
                Assert.Equal("Unchanged title", rootElement.GetProperty("Title").GetString());
                Assert.Equal("Unchanged text", rootElement.GetProperty("Text").GetString());
                Assert.Equal(created.Id, rootElement.GetProperty("Id").GetString());
                Assert.True(rootElement.GetProperty("IsCompleted").GetBoolean());
                Assert.True(rootElement.GetProperty("UnknownField").GetProperty("kept").GetBoolean());
            }
            Assert.False((await otherLessons.GetLessonAsync(created.Id))!.IsCompleted);
            Assert.Equal("Second workspace copy", (await otherLessons.GetLessonAsync(created.Id))!.Title);

            first = await WorkspaceStore.OpenAsync(root, firstId);
            lessons = (IWorkspaceLearningLessonStore)first;
            var reopened = Assert.IsType<WorkspaceLearningLesson>(await lessons.GetLessonAsync(created.Id));
            Assert.True(reopened.IsCompleted);
            var renamed = await lessons.UpdateLessonTitleAsync(path.Id, created.Id, "Still completed");
            Assert.True(renamed!.IsCompleted);
            var incomplete = await operations.SetCompletionAsync(firstId, lessons, path.Id, created.Id, false);
            Assert.False(incomplete.Lesson!.IsCompleted);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("title")]
    [InlineData("text")]
    [InlineData("completion")]
    public async Task ValidLessonPatchesPreserveAllUnknownPropertiesAndLegacyFields(string action)
    {
        var root = NewRoot();
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspace);
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lessons = (IWorkspaceLearningLessonStore)store;
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Original", "Original text");
            await lessons.CreateLessonAsync(lesson);
            // Legacy entry has no IsCompleted; unknown properties include a nested value and a repeated
            // unknown name, intentionally retained without giving it any product meaning.
            var legacy = System.Text.Json.JsonSerializer.Serialize(new
            {
                lesson.Id, lesson.PathId, lesson.Title, lesson.Text,
                CreatedAtUtcTicks = lesson.CreatedAtUtc.UtcTicks
            });
            SetLessonJson(store.WorkspaceFilePath, lesson.Id,
                legacy[..^1] + ",\"Future\":{\"nested\":[1,null,true]},\"Future\":\"kept\"}");
            var updated = action switch
            {
                "title" => await lessons.UpdateLessonTitleAsync(path.Id, lesson.Id, " New title "),
                "text" => await lessons.UpdateLessonTextAsync(path.Id, lesson.Id, "  "),
                "completion" => await lessons.UpdateLessonCompletionAsync(path.Id, lesson.Id, true),
                _ => throw new InvalidOperationException()
            };
            Assert.NotNull(updated);
            using var json = System.Text.Json.JsonDocument.Parse(ReadLessonJson(store.WorkspaceFilePath, lesson.Id));
            var value = json.RootElement;
            var unknown = value.EnumerateObject().Where(p => p.Name == "Future").Select(p => p.Value.GetRawText()).ToArray();
            Assert.Equal(new[] { "{\"nested\":[1,null,true]}", "\"kept\"" }, unknown);
            Assert.Equal(action == "title" ? "New title" : lesson.Title, value.GetProperty("Title").GetString());
            Assert.Equal(action == "text" ? null : lesson.Text, value.GetProperty("Text").GetString());
            Assert.Equal(action == "completion", value.TryGetProperty("IsCompleted", out var completed));
            if (action == "completion") Assert.True(completed.GetBoolean());
            Assert.Equal(lesson.Id, value.GetProperty("Id").GetString());
            Assert.Equal(lesson.PathId, value.GetProperty("PathId").GetString());
            Assert.Equal(lesson.CreatedAtUtc.UtcTicks, value.GetProperty("CreatedAtUtcTicks").GetInt64());
            var reopened = (IWorkspaceLearningLessonStore)await WorkspaceStore.OpenAsync(root, workspace);
            Assert.Equal(updated, await reopened.GetLessonAsync(lesson.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RenameUpdatesOnlySelectedExistingLessonAndSurvivesReopen()
    {
        var root = NewRoot();
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstId);
            var second = await WorkspaceStore.OpenAsync(root, secondId);
            var firstLessons = (IWorkspaceLearningLessonStore)first;
            var secondLessons = (IWorkspaceLearningLessonStore)second;
            var path = WorkspaceLearningPath.Create("Parent");
            var otherPath = WorkspaceLearningPath.Create("Other parent");
            await first.CreateLearningPathAsync(path);
            await first.CreateLearningPathAsync(otherPath);
            await second.CreateLearningPathAsync(path);
            var operations = new LearningLessonOperations();
            var created = Assert.IsType<WorkspaceLearningLesson>((await operations.CreateAsync(firstId, firstLessons,
                path.Id, "Original", "Keep this text")).Lesson);
            Assert.True(WorkspaceLearningLesson.TryCreateStored(created.Id, path.Id, "Separate workspace",
                null, created.CreatedAtUtc.UtcTicks, out var foreignLesson));
            var foreign = Assert.IsType<WorkspaceLearningLesson>(foreignLesson);
            await secondLessons.CreateLessonAsync(foreign);

            Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
                (await operations.RenameAsync(secondId, firstLessons, path.Id, created.Id, "No write")).Status);
            Assert.Equal(LearningLessonOperationStatus.ParentMismatch,
                (await operations.RenameAsync(firstId, firstLessons, otherPath.Id, created.Id, "No write")).Status);
            Assert.Equal(LearningLessonOperationStatus.NotFound,
                (await operations.RenameAsync(firstId, firstLessons, path.Id, Guid.NewGuid().ToString("N"), "No write")).Status);
            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.RenameAsync(firstId, firstLessons, path.Id, created.Id, new string('x', 121))).Status);
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.RenameAsync(firstId,
                    firstLessons, path.Id, created.Id, "No write", cancelled.Token));
            }
            Assert.Equal(created, await firstLessons.GetLessonAsync(created.Id));

            var renamed = await operations.RenameAsync(firstId, firstLessons, path.Id, created.Id, "  Updated  ");
            Assert.Equal(LearningLessonOperationStatus.Completed, renamed.Status);
            Assert.Equal("Updated", renamed.Lesson!.Title);
            Assert.Equal(created.Id, renamed.Lesson.Id);
            Assert.Equal(created.PathId, renamed.Lesson.PathId);
            Assert.Equal(created.Text, renamed.Lesson.Text);
            Assert.Equal(created.CreatedAtUtc, renamed.Lesson.CreatedAtUtc);
            Assert.Equal("Separate workspace", (await secondLessons.GetLessonAsync(foreign.Id))!.Title);

            var direct = WorkspaceLearningLesson.Create(path.Id, "Store original", "Initial text");
            await firstLessons.CreateLessonAsync(direct);
            const long latestTicks = 638500000000000000;
            SetLessonJson(first.WorkspaceFilePath, direct.Id,
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    Id = direct.Id,
                    PathId = path.Id,
                    Title = "Persisted current title",
                    Text = "Persisted current text",
                    CreatedAtUtcTicks = latestTicks
                }));
            var currentJson = ReadLessonJson(first.WorkspaceFilePath, direct.Id);
            Assert.Null(await firstLessons.UpdateLessonTitleAsync(otherPath.Id, direct.Id, "Wrong parent"));
            Assert.Equal(currentJson, ReadLessonJson(first.WorkspaceFilePath, direct.Id));
            Assert.Equal("Persisted current title", (await firstLessons.GetLessonAsync(direct.Id))!.Title);
            var fromStore = await firstLessons.UpdateLessonTitleAsync(path.Id, direct.Id, "  Store renamed  ");
            Assert.Equal("Store renamed", fromStore!.Title);
            Assert.Equal(direct.Id, fromStore.Id);
            Assert.Equal(path.Id, fromStore.PathId);
            Assert.Equal("Persisted current text", fromStore.Text);
            Assert.Equal(new DateTimeOffset(latestTicks, TimeSpan.Zero), fromStore.CreatedAtUtc);
            Assert.Equal(fromStore, await firstLessons.GetLessonAsync(direct.Id));

            first = await WorkspaceStore.OpenAsync(root, firstId);
            firstLessons = (IWorkspaceLearningLessonStore)first;
            var reopened = await firstLessons.GetLessonAsync(created.Id);
            Assert.Equal(renamed.Lesson, reopened);
            Assert.Equal(10, ReadSchemaVersion(first.WorkspaceFilePath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TextPatchPreservesCurrentFieldsValidatesScopeAndSurvivesReopen()
    {
        var root = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var otherWorkspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var otherStore = await WorkspaceStore.OpenAsync(root, otherWorkspaceId);
            var lessons = (IWorkspaceLearningLessonStore)store;
            var otherLessons = (IWorkspaceLearningLessonStore)otherStore;
            var path = WorkspaceLearningPath.Create("Parent");
            var otherPath = WorkspaceLearningPath.Create("Other parent");
            await store.CreateLearningPathAsync(path);
            await store.CreateLearningPathAsync(otherPath);
            await otherStore.CreateLearningPathAsync(path);
            var operations = new LearningLessonOperations();
            var created = Assert.IsType<WorkspaceLearningLesson>((await operations.CreateAsync(workspaceId,
                lessons, path.Id, "Original title", "old text")).Lesson);
            var originalJson = ReadLessonJson(store.WorkspaceFilePath, created.Id);

            Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
                (await operations.UpdateTextAsync(otherWorkspaceId, lessons, path.Id, created.Id, "blocked")).Status);
            Assert.Equal(LearningLessonOperationStatus.ParentMismatch,
                (await operations.UpdateTextAsync(workspaceId, lessons, otherPath.Id, created.Id, "blocked")).Status);
            Assert.Equal(LearningLessonOperationStatus.NotFound,
                (await operations.UpdateTextAsync(workspaceId, lessons, path.Id, Guid.NewGuid().ToString("N"), "blocked")).Status);
            Assert.Equal(originalJson, ReadLessonJson(store.WorkspaceFilePath, created.Id));
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id, "blocked", cancelled.Token));
            }
            Assert.Equal(originalJson, ReadLessonJson(store.WorkspaceFilePath, created.Id));

            var renamed = await lessons.UpdateLessonTitleAsync(path.Id, created.Id, "Current stored title");
            Assert.Equal("Current stored title", renamed!.Title);
            const long currentTicks = 638500000000000000;
            SetLessonTimestamp(store.WorkspaceFilePath, created.Id, currentTicks);
            var withCurrentFields = await lessons.GetLessonAsync(created.Id);
            Assert.NotNull(withCurrentFields);

            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id,
                    new string('x', WorkspaceLearningLesson.MaximumTextLength + 1))).Status);
            Assert.Equal(withCurrentFields, await lessons.GetLessonAsync(created.Id));

            var updated = await operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id, "  replacement  ");
            Assert.Equal(LearningLessonOperationStatus.Completed, updated.Status);
            Assert.Equal("replacement", updated.Lesson!.Text);
            Assert.Equal("Current stored title", updated.Lesson.Title);
            Assert.Equal(created.Id, updated.Lesson.Id);
            Assert.Equal(path.Id, updated.Lesson.PathId);
            Assert.Equal(new DateTimeOffset(currentTicks, TimeSpan.Zero), updated.Lesson.CreatedAtUtc);

            var empty = await operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id, string.Empty);
            Assert.Null(empty.Lesson!.Text);
            var bounded = await operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id,
                new string('x', WorkspaceLearningLesson.MaximumTextLength));
            Assert.Equal(WorkspaceLearningLesson.MaximumTextLength, bounded.Lesson!.Text!.Length);
            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id,
                    new string('x', WorkspaceLearningLesson.MaximumTextLength + 1))).Status);

            await Assert.ThrowsAsync<LearningPathNotFoundException>(async () =>
                await lessons.UpdateLessonTextAsync(Guid.NewGuid().ToString("N"), created.Id, "blocked"));

            var foreign = WorkspaceLearningLesson.Create(path.Id, "Separate workspace", "foreign body");
            await otherLessons.CreateLessonAsync(foreign);
            Assert.Equal("foreign body", (await otherLessons.GetLessonAsync(foreign.Id))!.Text);

            store = await WorkspaceStore.OpenAsync(root, workspaceId);
            lessons = (IWorkspaceLearningLessonStore)store;
            var reopened = await lessons.GetLessonAsync(created.Id);
            Assert.Equal(bounded.Lesson, reopened);
            Assert.Equal(10, ReadSchemaVersion(store.WorkspaceFilePath));

            SetLessonJson(store.WorkspaceFilePath, created.Id, "{");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                operations.UpdateTextAsync(workspaceId, lessons, path.Id, created.Id, "must not overwrite"));
            Assert.Equal("{", ReadLessonJson(store.WorkspaceFilePath, created.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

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
            Assert.True(WorkspaceLearningPath.TryCreateStored("00000000000000000000000000000001", "Path one", 638000000000000000, out var firstPathValue));
            Assert.True(WorkspaceLearningPath.TryCreateStored("00000000000000000000000000000002", "Path two", 638000000000000000, out var secondPathValue));
            var firstPath = Assert.IsType<WorkspaceLearningPath>(firstPathValue);
            var secondPath = Assert.IsType<WorkspaceLearningPath>(secondPathValue);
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
            Assert.Empty((await operations.ListAsync(secondId, secondLessons, firstPath.Id)).Lessons);

            Assert.True(WorkspaceLearningLesson.TryCreateStored(a.Lesson.Id, secondPath.Id, "Duplicate ID",
                null, a.Lesson.CreatedAtUtc.UtcTicks, out var duplicateIdInOtherPath));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                firstLessons.CreateLessonAsync(Assert.IsType<WorkspaceLearningLesson>(duplicateIdInOtherPath)));
            Assert.Equal(a.Lesson, await firstLessons.GetLessonAsync(a.Lesson.Id));

            Assert.True(WorkspaceLearningLesson.TryCreateStored(a.Lesson.Id, firstPath.Id, "Other workspace copy",
                null, a.Lesson.CreatedAtUtc.UtcTicks, out var sameIdInOtherWorkspace));
            await secondLessons.CreateLessonAsync(Assert.IsType<WorkspaceLearningLesson>(sameIdInOtherWorkspace));
            Assert.Equal(a.Lesson, await firstLessons.GetLessonAsync(a.Lesson.Id));
            Assert.Equal("Other workspace copy", (await secondLessons.GetLessonAsync(a.Lesson.Id))!.Title);
            Assert.Equal("Other workspace copy", Assert.Single(await secondLessons.ListLessonsAsync(firstPath.Id)).Title);

            Assert.Equal(LearningLessonOperationStatus.WorkspaceMismatch,
                (await operations.GetAsync(secondId, firstLessons, a.Lesson.Id)).Status);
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
            command.CommandText = "PRAGMA user_version;";
            Assert.Equal(10, Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
            command.CommandText = "SELECT id,kind FROM workspace_identity;";
            using (var identity = command.ExecuteReader())
            {
                Assert.True(identity.Read());
                Assert.Equal(firstId.Value, identity.GetString(0));
                Assert.Equal("workspace", identity.GetString(1));
            }
            command.CommandText = "SELECT COUNT(*) FROM learning_paths;";
            Assert.Equal(2L, (long)command.ExecuteScalar()!);
            command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
            command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{a.Lesson.Id}");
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

            SetLessonJson(store.WorkspaceFilePath, lesson.Id, "{");
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.GetLessonAsync(lesson.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.ListLessonsAsync(path.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => operations.RenameAsync(workspaceId,
                capability, path.Id, lesson.Id, "Must not overwrite"));
            Assert.Equal("{", ReadLessonJson(store.WorkspaceFilePath, lesson.Id));

            var baseJson = $$"""{"Id":"{{lesson.Id}}","PathId":"{{path.Id}}","Title":"Unique title","Text":null,"CreatedAtUtcTicks":638000000000000000}""";
            foreach (var invalidTimestamp in new[]
                     {
                         $$"""{"Id":"{{lesson.Id}}","PathId":"{{path.Id}}","Title":"Unique title","Text":null}""",
                         baseJson.Replace("638000000000000000", "null", StringComparison.Ordinal),
                         baseJson.Replace("638000000000000000", "\"not ticks\"", StringComparison.Ordinal)
                     })
            {
                SetLessonJson(store.WorkspaceFilePath, lesson.Id, invalidTimestamp);
                await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.GetLessonAsync(lesson.Id));
                await Assert.ThrowsAsync<WorkspaceDatabaseException>(async () => await capability.ListLessonsAsync(path.Id));
            }

            var legacyJson = $$"""{"Id":"{{lesson.Id}}","PathId":"{{path.Id}}","Title":"Unique title","Text":null,"CreatedAtUtcTicks":638000000000000000}""";
            SetLessonJson(store.WorkspaceFilePath, lesson.Id, legacyJson);
            var legacy = Assert.IsType<WorkspaceLearningLesson>(await capability.GetLessonAsync(lesson.Id));
            Assert.False(legacy.IsCompleted);
            SetLessonJson(store.WorkspaceFilePath, lesson.Id,
                legacyJson.Replace("\"Title\":\"Unique title\"", "\"Title\":\"Unique title\",\"IsCompleted\":\"yes\"", StringComparison.Ordinal));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => capability.UpdateLessonCompletionAsync(path.Id, lesson.Id, true));
            Assert.Contains("IsCompleted", ReadLessonJson(store.WorkspaceFilePath, lesson.Id));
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
            SetLessonTimestamp(store.WorkspaceFilePath, first.Id, 638000000000000000);
            SetLessonTimestamp(store.WorkspaceFilePath, second.Id, 638000000000000000);

            var actual = await capability.ListLessonsAsync(path.Id);
            Assert.Equal(new[] { first.Id, second.Id }.Order(StringComparer.Ordinal), actual.Select(item => item.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Suite", "Integration")]
    public async Task MalformedUtf16IsRejectedWithoutReplacingStoredLesson(bool highSurrogate)
    {
        var root = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var lessons = (IWorkspaceLearningLessonStore)store;
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var operations = new LearningLessonOperations();
            var malformed = "invalid " + (highSurrogate ? (char)0xd800 : (char)0xdc00);
            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.CreateAsync(workspaceId, lessons, path.Id, malformed, "valid")).Status);
            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.CreateAsync(workspaceId, lessons, path.Id, "valid", malformed)).Status);
            Assert.Empty(await lessons.ListLessonsAsync(path.Id));

            const string valid = "Grüße \U0001F680 <test>";
            var lesson = Assert.IsType<WorkspaceLearningLesson>((await operations.CreateAsync(
                workspaceId, lessons, path.Id, valid, valid)).Lesson);
            var before = ReadLessonJson(store.WorkspaceFilePath, lesson.Id);
            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.RenameAsync(workspaceId, lessons, path.Id, lesson.Id, malformed)).Status);
            Assert.Equal(LearningLessonOperationStatus.InvalidLesson,
                (await operations.UpdateTextAsync(workspaceId, lessons, path.Id, lesson.Id, malformed)).Status);
            Assert.Equal(before, ReadLessonJson(store.WorkspaceFilePath, lesson.Id));
            var reopened = await WorkspaceStore.OpenAsync(root, workspaceId);
            Assert.Equal(lesson, await ((IWorkspaceLearningLessonStore)reopened).GetLessonAsync(lesson.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("Title", "\"Other title\"")]
    [InlineData("Text", "\"Other text\"")]
    [InlineData("IsCompleted", "true")]
    [InlineData("CreatedAtUtcTicks", "638000000000000000")]
    [Trait("Suite", "Integration")]
    public async Task DuplicateKnownLessonFieldCannotBeReadOrSilentlyOverwritten(string field, string value)
    {
        var root = NewRoot();
        try
        {
            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var lessons = (IWorkspaceLearningLessonStore)store;
            var path = WorkspaceLearningPath.Create("Path");
            await store.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Title", "Text");
            await lessons.CreateLessonAsync(lesson);
            var original = ReadLessonJson(store.WorkspaceFilePath, lesson.Id);
            var ambiguous = original[..^1] + ",\"" + field + "\":" + value + "}";
            SetLessonJson(store.WorkspaceFilePath, lesson.Id, ambiguous);

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => lessons.GetLessonAsync(lesson.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => lessons.ListLessonsAsync(path.Id));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => lessons.UpdateLessonTitleAsync(path.Id, lesson.Id, "No write"));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => lessons.UpdateLessonTextAsync(path.Id, lesson.Id, "No write"));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => lessons.UpdateLessonCompletionAsync(path.Id, lesson.Id, true));
            Assert.Equal(ambiguous, ReadLessonJson(store.WorkspaceFilePath, lesson.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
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

    private static string ReadLessonJson(string databasePath, string lessonId)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{lessonId}");
        return (string)command.ExecuteScalar()!;
    }

    private static void SetLessonTimestamp(string databasePath, string lessonId, long ticks)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
        command.Parameters.AddWithValue("$key", $"learning.lesson.v1:{lessonId}");
        var json = JsonNode.Parse((string)command.ExecuteScalar()!)!;
        json["CreatedAtUtcTicks"] = ticks;
        command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
        command.Parameters.AddWithValue("$value", json.ToJsonString());
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static int ReadSchemaVersion(string databasePath)
    {
        using var connection = SqliteTestConnectionFactory.Open(databasePath, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-lessons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
