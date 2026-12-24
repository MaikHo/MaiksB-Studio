using System.Text.Json.Nodes;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Infrastructure.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceSnapshotRestorerTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CoreRestorePreservesAuthoritativeDataWithNewIdentityAndPassiveReferences()
    {
        var root = NewRoot();
        var liveRoot = Path.Combine(root, "live");
        var snapshotPath = Path.Combine(root, "snapshot.sqlite");
        var targetRoot = Path.Combine(root, "restored");
        var oldSourceRoot = Path.Combine(root, "old-source");
        Directory.CreateDirectory(oldSourceRoot);
        try
        {
            var oldId = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(liveRoot, oldId);
            await live.SetAsync("custom.value", $"opaque authored value containing {oldId.Value}");
            var oldSource = Guid.NewGuid().ToString("N");
            await live.GrantSourceAsync(oldSource, oldSourceRoot, CancellationToken.None);
            var bookmarkRevision = new string('b', 64);
            Assert.True(BookmarkReference.TryCreate(oldId, oldSource, "saved.md", bookmarkRevision, out var bookmark));
            Assert.Equal(BookmarkSaveStatus.Saved, await live.SaveBookmarkAsync(bookmark!));

            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(oldId, live.Notes,
                $"authored text retains literal identity {oldId.Value}")).Note);
            Assert.Equal(NoteOperationStatus.Completed,
                (await new NoteOperations().SetSourceReferenceAsync(oldId, live.Notes, note, bookmark)).Status);

            var learning = (IWorkspaceLearningPathStore)live;
            var lessons = (IWorkspaceLearningLessonStore)live;
            var exercises = (IWorkspaceLearningExerciseStore)live;
            var flashcards = (IWorkspaceLearningFlashcardStore)live;
            var path = WorkspaceLearningPath.Create("restored path");
            await learning.CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "retained lesson", "lesson body");
            await lessons.CreateLessonAsync(lesson);
            await exercises.CreateExerciseAsync(WorkspaceLearningExercise.Create(lesson.Id, "retained exercise", "hint"));
            await flashcards.CreateFlashcardAsync(WorkspaceLearningFlashcard.Create(lesson.Id, "front", "back"));

            Assert.True(ResearchExperiment.TryCreate(ResearchExperimentKind.Measurement, "research question",
                "research setup", "tool-v1", "data-v2", ["step one"], [$"source:{oldSource}"],
                [new ResearchExperimentMeasure("count", "12")], out var experiment));
            await ((IWorkspaceResearchExperimentStore)live).CreateResearchExperimentAsync(experiment!);

            var conversation = await new ConversationOperations().SaveAsync(oldId, live.Conversations,
                [new ConversationMessage(ConversationSpeaker.User, $"keep this literal {oldId.Value}"),
                 new ConversationMessage(ConversationSpeaker.Assistant, "retained answer")]);
            Assert.Equal(ConversationOperationStatus.Completed, conversation.Status);
            var snapshotResult = await new CreateWorkspaceSnapshot().ExecuteAsync(oldId,
                (IWorkspaceSnapshotStore)live, snapshotPath);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshotResult.Status);
            using (var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = snapshotPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                snapshot.Open();
                using var select = snapshot.CreateCommand();
                select.CommandText = "SELECT key,value FROM workspace_values WHERE key LIKE 'chat.conversation.v1:%';";
                using var reader = select.ExecuteReader();
                Assert.True(reader.Read());
                var key = reader.GetString(0);
                var json = reader.GetString(1);
                reader.Close();
                var stored = JsonNode.Parse(json)!.AsObject();
                stored["FutureMetadata"] = $"retain {oldId.Value}";
                using var update = snapshot.CreateCommand();
                update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                update.Parameters.AddWithValue("$value", stored.ToJsonString());
                update.Parameters.AddWithValue("$key", key);
                update.ExecuteNonQuery();
            }
            var sourceBytes = await File.ReadAllBytesAsync(snapshotPath);
            var liveBytes = await File.ReadAllBytesAsync(live.WorkspaceFilePath);

            var result = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(),
                snapshotPath, targetRoot);
            Assert.Equal(WorkspaceRestoreStatus.Restored, result.Status);
            var newId = Assert.IsType<WorkspaceId>(result.WorkspaceId);
            Assert.NotEqual(oldId, newId);
            Assert.Equal(newId.Value, (await new WorkspaceIdentityResolver().ResolveAsync(targetRoot, default)).Id.Value);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(targetRoot));
            Assert.Equal(sourceBytes, await File.ReadAllBytesAsync(snapshotPath));
            Assert.Equal(liveBytes, await File.ReadAllBytesAsync(live.WorkspaceFilePath));

            var restored = (WorkspaceStore)await new WorkspaceStoreFactory().OpenAsync(targetRoot, newId, default);
            Assert.Equal($"opaque authored value containing {oldId.Value}", await restored.GetAsync("custom.value"));
            Assert.Equal($"authored text retains literal identity {oldId.Value}", Assert.Single(await restored.Notes.ListNotesAsync()).Content);
            var restoredNote = Assert.Single(await restored.Notes.ListNotesAsync());
            Assert.Equal(newId.Value, restoredNote.SourceReference!.WorkspaceId.Value);
            Assert.Equal(oldSource, restoredNote.SourceReference.SourceId);
            Assert.Equal(bookmarkRevision, Assert.Single(await restored.ListBookmarksAsync(newId.Value)).Revision);

            var grants = await ((ISourceGrantStore)restored).GetSourceGrantsAsync(newId.Value, default);
            Assert.Equal(oldSource, Assert.Single(grants).SourceId);
            Assert.False(grants[0].IsEnabled);
            Assert.Empty(await restored.GetIndexedSourceIdsAsync(newId.Value, default));
            Assert.Equal(path.Name, Assert.Single(await learningList(restored).ListLearningPathsAsync()).Name);
            var restoredLesson = Assert.Single(await lessonList(restored).ListLessonsAsync(path.Id));
            Assert.Equal(lesson.Id, restoredLesson.Id);
            Assert.Equal("retained exercise", Assert.Single(await exerciseList(restored).ListExercisesAsync(lesson.Id)).Prompt);
            Assert.Equal("front", Assert.Single(await flashcardList(restored).ListFlashcardsAsync(lesson.Id)).Front);
            Assert.Equal(experiment!.Question,
                Assert.Single(await researchList(restored).ListResearchExperimentsAsync()).Question);
            var reopenedConversation = await new ConversationOperations().GetAsync(newId, restored.Conversations,
                conversation.Conversation!.Id);
            Assert.Equal(ConversationOperationStatus.Completed, reopenedConversation.Status);
            Assert.Equal($"keep this literal {oldId.Value}", reopenedConversation.Conversation!.Messages[0].Content);
            Assert.Equal(newId.Value, reopenedConversation.Conversation.WorkspaceId);
            var preservedConversationJson = await restored.Conversations.GetConversationJsonAsync(
                conversation.Conversation.Id, default);
            Assert.Equal($"retain {oldId.Value}", JsonNode.Parse(preservedConversationJson!)!["FutureMetadata"]!.GetValue<string>());

            var freshRoot = Path.Combine(root, "fresh-source");
            Directory.CreateDirectory(freshRoot);
            await File.WriteAllTextAsync(Path.Combine(freshRoot, "fresh.md"), "fresh grant unique restore marker");
            var freshSource = Guid.NewGuid().ToString("N");
            await restored.GrantSourceAsync(freshSource, freshRoot, default);
            var freshGrant = Assert.Single(await ((ISourceGrantStore)restored).GetSourceGrantsAsync(newId.Value, default),
                grant => grant.IsEnabled);
            var reconciled = await new ReconcileSource(new MarkdownSourceScanner()).ExecuteAsync(restored,
                newId.Value, freshGrant);
            Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
            Assert.Equal([freshSource], await restored.GetIndexedSourceIdsAsync(newId.Value, default));
            Assert.Equal("fresh.md", Assert.Single(await restored.SearchAsync(newId.Value,
                "fresh grant unique restore marker", 10, [freshSource], default)).RelativePath);
        }
        finally { Directory.Delete(root, recursive: true); }

        static IWorkspaceLearningPathStore learningList(WorkspaceStore store) => store;
        static IWorkspaceLearningLessonStore lessonList(WorkspaceStore store) => store;
        static IWorkspaceLearningExerciseStore exerciseList(WorkspaceStore store) => store;
        static IWorkspaceLearningFlashcardStore flashcardList(WorkspaceStore store) => store;
        static IWorkspaceResearchExperimentStore researchList(WorkspaceStore store) => store;
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RestoreRejectsInconsistentReferencesAndPreservesExistingTargetsAndInput()
    {
        var root = NewRoot();
        try
        {
            var live = await WorkspaceStore.OpenAsync(Path.Combine(root, "live"), WorkspaceId.Create());
            var path = WorkspaceLearningPath.Create("synthetic parent");
            await ((IWorkspaceLearningPathStore)live).CreateLearningPathAsync(path);
            var lesson = WorkspaceLearningLesson.Create(path.Id, "synthetic lesson");
            await ((IWorkspaceLearningLessonStore)live).CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)live).CreateExerciseAsync(
                WorkspaceLearningExercise.Create(lesson.Id, "synthetic child"));
            var conversation = await new ConversationOperations().SaveAsync(WorkspaceId.Parse(live.Id), live.Conversations,
                [new ConversationMessage(ConversationSpeaker.User, "question"),
                 new ConversationMessage(ConversationSpeaker.Assistant, "answer")]);
            Assert.Equal(ConversationOperationStatus.Completed, conversation.Status);
            var snapshotPath = Path.Combine(root, "snapshot.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(WorkspaceId.Parse(live.Id),
                    (IWorkspaceSnapshotStore)live, snapshotPath)).Status);
            var corruptedPath = Path.Combine(root, "corrupt-reference.sqlite");
            File.Copy(snapshotPath, corruptedPath);
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = corruptedPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                connection.Open();
                using var select = connection.CreateCommand();
                select.CommandText = "SELECT key,value FROM workspace_values WHERE key LIKE 'chat.conversation.v1:%';";
                using var reader = select.ExecuteReader();
                Assert.True(reader.Read());
                var key = reader.GetString(0);
                var value = reader.GetString(1);
                reader.Close();
                var document = JsonNode.Parse(value)!.AsObject();
                document["WorkspaceId"] = WorkspaceId.Create().Value;
                using var update = connection.CreateCommand();
                update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                update.Parameters.AddWithValue("$value", document.ToJsonString());
                update.Parameters.AddWithValue("$key", key);
                update.ExecuteNonQuery();
            }
            var malformedInputs = new List<string>();
            var truncatedPath = Path.Combine(root, "truncated.sqlite");
            await File.WriteAllBytesAsync(truncatedPath, (await File.ReadAllBytesAsync(snapshotPath))[..64]);
            malformedInputs.Add(truncatedPath);
            var wrongRolePath = Path.Combine(root, "index-role.sqlite");
            File.Copy(Path.Combine(Path.GetDirectoryName(live.WorkspaceFilePath)!, "index.sqlite"), wrongRolePath);
            malformedInputs.Add(wrongRolePath);
            var sidecarPath = Path.Combine(root, "sidecar.sqlite");
            File.Copy(snapshotPath, sidecarPath);
            await File.WriteAllBytesAsync(sidecarPath + "-wal", [1, 2, 3]);
            malformedInputs.Add(sidecarPath);
            var futureSchemaPath = Path.Combine(root, "future-schema.sqlite");
            File.Copy(snapshotPath, futureSchemaPath);
            using (var future = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = futureSchemaPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                future.Open();
                using var command = future.CreateCommand();
                command.CommandText = "PRAGMA user_version=999;";
                command.ExecuteNonQuery();
            }
            malformedInputs.Add(futureSchemaPath);
            var inconsistentLearningPath = Path.Combine(root, "inconsistent-learning.sqlite");
            File.Copy(snapshotPath, inconsistentLearningPath);
            using (var inconsistent = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = inconsistentLearningPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                inconsistent.Open();
                using var select = inconsistent.CreateCommand();
                select.CommandText = "SELECT key,value FROM workspace_values WHERE key LIKE 'learning.exercise.v1:%';";
                using var reader = select.ExecuteReader();
                Assert.True(reader.Read());
                var key = reader.GetString(0);
                var value = reader.GetString(1);
                reader.Close();
                var document = JsonNode.Parse(value)!.AsObject();
                document["LessonId"] = Guid.NewGuid().ToString("N");
                using var update = inconsistent.CreateCommand();
                update.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                update.Parameters.AddWithValue("$value", document.ToJsonString());
                update.Parameters.AddWithValue("$key", key);
                update.ExecuteNonQuery();
            }
            malformedInputs.Add(inconsistentLearningPath);
            var malformedBytes = malformedInputs.ToDictionary(path => path, File.ReadAllBytes);
            foreach (var malformed in malformedInputs)
            {
                var malformedTarget = Path.Combine(root, "reject-" + Path.GetFileNameWithoutExtension(malformed));
                Assert.Equal(WorkspaceRestoreStatus.Rejected,
                    (await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), malformed,
                        malformedTarget)).Status);
                Assert.False(Directory.Exists(malformedTarget));
                Assert.Equal(malformedBytes[malformed], await File.ReadAllBytesAsync(malformed));
            }

            var inputBytes = await File.ReadAllBytesAsync(corruptedPath);
            var rejectedTarget = Path.Combine(root, "rejected-target");
            var rejected = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(),
                corruptedPath, rejectedTarget);
            Assert.Equal(WorkspaceRestoreStatus.Rejected, rejected.Status);
            Assert.False(Directory.Exists(rejectedTarget));
            Assert.Equal(inputBytes, await File.ReadAllBytesAsync(corruptedPath));

            var existingTarget = Path.Combine(root, "already-there");
            Directory.CreateDirectory(existingTarget);
            var sentinel = Path.Combine(existingTarget, "sentinel");
            await File.WriteAllTextAsync(sentinel, "preserve existing target");
            var collision = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(),
                snapshotPath, existingTarget);
            Assert.Equal(WorkspaceRestoreStatus.TargetExists, collision.Status);
            Assert.Equal("preserve existing target", await File.ReadAllTextAsync(sentinel));

            var raceTarget = Path.Combine(root, "concurrent-target");
            var races = await Task.WhenAll(
                new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshotPath, raceTarget),
                new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshotPath, raceTarget));
            Assert.Single(races, outcome => outcome.Status == WorkspaceRestoreStatus.Restored);
            Assert.Single(races, outcome => outcome.Status == WorkspaceRestoreStatus.TargetExists);
            Assert.True(File.Exists(Path.Combine(raceTarget, ".maiksb-workspace-id")));
            Assert.Empty(Directory.EnumerateDirectories(root, ".concurrent-target.restore-*.tmp"));

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var cancelledTarget = Path.Combine(root, "cancelled");
            Assert.Equal(WorkspaceRestoreStatus.Cancelled,
                (await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshotPath,
                    cancelledTarget, cancelled.Token)).Status);
            Assert.False(Directory.Exists(cancelledTarget));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-safe-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
