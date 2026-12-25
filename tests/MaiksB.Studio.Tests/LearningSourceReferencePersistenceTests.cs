using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningSourceReferencePersistenceTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task AllFourOwnersRoundTripAndRestoreWithoutReinterpretingReferences()
    {
        var temp = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp") ? "/private/tmp" : Path.GetTempPath();
        var root = Path.Combine(temp, "maiksb-refs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        MarkdownSourceScanner.ValidateExplicitRoot(root);
        try
        {
            var id = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(Path.Combine(root, "live"), id);
            var path = WorkspaceLearningPath.Create("Path");
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Exercise");
            var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Front", "Back");
            await live.CreateLearningPathAsync(path);
            await live.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)live).CreateExerciseAsync(exercise);
            await ((IWorkspaceLearningFlashcardStore)live).CreateFlashcardAsync(card);
            var owners = new[]
            {
                MakeOwner(LearningSourceOwnerKind.Path,path.Id,null,path.Id),
                MakeOwner(LearningSourceOwnerKind.Lesson,path.Id,lesson.Id,lesson.Id),
                MakeOwner(LearningSourceOwnerKind.Exercise,path.Id,lesson.Id,exercise.Id),
                MakeOwner(LearningSourceOwnerKind.Flashcard,path.Id,lesson.Id,card.Id)
            };
            var store = (IWorkspaceLearningSourceReferenceStore)live;
            var operations = new LearningSourceReferenceOperations();
            foreach (var owner in owners)
            {
                var initial = (await operations.ReadAsync(id, store, owner)).Snapshot!;
                Assert.Empty(initial.References);
                var literal = $"Reference {owner.Kind} {id.Value}";
                var saved = await operations.SaveAsync(id, store, initial, [literal, "https://example.invalid"]);
                Assert.Equal(LearningSourceReferenceStatus.Completed, saved.Status);
                Assert.Equal(LearningSourceReferenceStatus.Conflict, (await operations.SaveAsync(id, store, initial, ["stale"])).Status);
                Assert.Equal(LearningSourceReferenceStatus.WorkspaceMismatch,
                    (await operations.ReadAsync(WorkspaceId.Create(), store, owner)).Status);
                Assert.Equal(literal, (await operations.ReadAsync(id, store, owner)).Snapshot!.References[0]);
            }
            var wrongParent = MakeOwner(LearningSourceOwnerKind.Exercise, path.Id, Guid.NewGuid().ToString("N"), exercise.Id);
            Assert.Equal(LearningSourceReferenceStatus.NotFound, (await operations.ReadAsync(id, store, wrongParent)).Status);
            var snapshot = Path.Combine(root,"backup.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(id, (IWorkspaceSnapshotStore)live, snapshot)).Status);
            var raw = await File.ReadAllBytesAsync(snapshot);
            var target = Path.Combine(root,"new");
            var restored = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshot, target);
            Assert.Equal(WorkspaceRestoreStatus.Restored, restored.Status);
            var newId = Assert.IsType<WorkspaceId>(restored.WorkspaceId);
            var newStore = (IWorkspaceLearningSourceReferenceStore)await new WorkspaceStoreFactory().OpenAsync(target,newId,default);
            foreach(var owner in owners)
            {
                var result = await operations.ReadAsync(newId,newStore,owner);
                Assert.Equal(LearningSourceReferenceStatus.Completed,result.Status);
                Assert.Equal($"Reference {owner.Kind} {id.Value}",result.Snapshot!.References[0]);
                Assert.Equal(newId.Value,result.Snapshot.WorkspaceId);
            }
            Assert.Equal(raw,await File.ReadAllBytesAsync(snapshot));
        }
        finally { Directory.Delete(root,true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("blob")]
    [InlineData("orphan")]
    [InlineData("invalid")]
    public async Task CorruptCitationInSnapshotCannotBePublished(string variant)
    {
        var temp = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp") ? "/private/tmp" : Path.GetTempPath();
        var root = Path.Combine(temp, "maiksb-refs-corrupt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        MarkdownSourceScanner.ValidateExplicitRoot(root);
        try
        {
            var id = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(Path.Combine(root,"live"),id);
            var path = WorkspaceLearningPath.Create("Path");
            await live.CreateLearningPathAsync(path);
            var owner = MakeOwner(LearningSourceOwnerKind.Path,path.Id,null,path.Id);
            var store = (IWorkspaceLearningSourceReferenceStore)live;
            var baseline = (await store.ReadAsync(owner)).Snapshot!;
            var ops = new LearningSourceReferenceOperations();
            Assert.Equal(LearningSourceReferenceStatus.Completed,(await ops.SaveAsync(id,store,baseline,["Literal"])).Status);
            var snapshot = Path.Combine(root,"backup.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created,(await new CreateWorkspaceSnapshot().ExecuteAsync(id,(IWorkspaceSnapshotStore)live,snapshot)).Status);
            using (var conn = SqliteTestConnectionFactory.Open(snapshot,SqliteOpenMode.ReadWrite))
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = variant switch {
                    "blob" => "UPDATE workspace_values SET key=CAST(key AS BLOB) WHERE key=$key;",
                    "orphan" => "UPDATE workspace_values SET key=$other WHERE key=$key;",
                    _ => "UPDATE workspace_values SET value='[null]' WHERE key=$key;"
                };
                cmd.Parameters.AddWithValue("$key","learning.source-refs.v1:path:"+path.Id);
                cmd.Parameters.AddWithValue("$other","learning.source-refs.v1:path:"+Guid.NewGuid().ToString("N"));
                Assert.Equal(1,cmd.ExecuteNonQuery());
            }
            var before = await File.ReadAllBytesAsync(snapshot);
            var target = Path.Combine(root,"restored");
            Assert.Equal(WorkspaceRestoreStatus.Rejected,(await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(),snapshot,target)).Status);
            Assert.False(Directory.Exists(target));
            Assert.Equal(before,await File.ReadAllBytesAsync(snapshot));
            Assert.Equal("Literal",Assert.Single((await store.ReadAsync(owner)).Snapshot!.References));
        }
        finally { Directory.Delete(root,true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("path")]
    [InlineData("lesson")]
    [InlineData("exercise")]
    [InlineData("flashcard")]
    public async Task BlobAliasForExistingParentPreventsCitationReadAndWrite(string variant)
    {
        var temp = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp") ? "/private/tmp" : Path.GetTempPath();
        var root = Directory.CreateDirectory(Path.Combine(temp, "maiksb-refs-parent-" + Guid.NewGuid().ToString("N")));
        MarkdownSourceScanner.ValidateExplicitRoot(root.FullName);
        try
        {
            var id = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(root.FullName, id);
            var path = WorkspaceLearningPath.Create("Path");
            var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson");
            var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Exercise");
            var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Front", "Back");
            await live.CreateLearningPathAsync(path);
            await live.CreateLessonAsync(lesson);
            await ((IWorkspaceLearningExerciseStore)live).CreateExerciseAsync(exercise);
            await ((IWorkspaceLearningFlashcardStore)live).CreateFlashcardAsync(card);
            var owner = variant == "flashcard"
                ? MakeOwner(LearningSourceOwnerKind.Flashcard, path.Id, lesson.Id, card.Id)
                : MakeOwner(LearningSourceOwnerKind.Exercise, path.Id, lesson.Id, exercise.Id);
            var store = (IWorkspaceLearningSourceReferenceStore)live;
            var ops = new LearningSourceReferenceOperations();
            var baseline = (await store.ReadAsync(owner)).Snapshot!;
            var saved = (await ops.SaveAsync(id, store, baseline, ["Original"])).Snapshot!;
            var key = variant switch
            {
                "path" => path.Id,
                "lesson" => "learning.lesson.v1:" + lesson.Id,
                "exercise" => "learning.exercise.v1:" + exercise.Id,
                _ => "learning.flashcard.v1:" + card.Id
            };
            var dbPath = Path.Combine(root.FullName, id.Value, "workspace.sqlite");
            var snapshot = root.FullName + "-snapshot.sqlite";
            try
            {
                Assert.Equal(WorkspaceSnapshotStatus.Created, (await new CreateWorkspaceSnapshot().ExecuteAsync(
                    id, (IWorkspaceSnapshotStore)live, snapshot)).Status);
                foreach (var source in new[] { dbPath, snapshot })
                {
                    using var conn = SqliteTestConnectionFactory.Open(source, SqliteOpenMode.ReadWrite);
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = variant == "path"
                        ? "INSERT INTO learning_paths(path_id,name,created_utc_ticks) SELECT CAST(path_id AS BLOB),name,created_utc_ticks FROM learning_paths WHERE path_id=$key;"
                        : "INSERT INTO workspace_values(key,value) SELECT CAST(key AS BLOB),value FROM workspace_values WHERE key=$key;";
                    cmd.Parameters.AddWithValue("$key", key);
                    Assert.Equal(1, cmd.ExecuteNonQuery());
                }
                var before = await File.ReadAllBytesAsync(snapshot);
                var target = Path.Combine(root.FullName, "restored");
                Assert.Equal(WorkspaceRestoreStatus.Rejected, (await new RestoreWorkspaceSnapshot().ExecuteAsync(
                    new WorkspaceSnapshotRestorer(), snapshot, target)).Status);
                Assert.False(Directory.Exists(target));
                Assert.Equal(before, await File.ReadAllBytesAsync(snapshot));
            }
            finally { File.Delete(snapshot); }
            // A BLOB alias alongside a valid TEXT row is corruption, not an authoritative parent.
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => store.ReadAsync(owner));
            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => ops.SaveAsync(id, store, saved, ["Must not write"]));
            using (var conn = SqliteTestConnectionFactory.Open(dbPath, SqliteOpenMode.ReadWrite))
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = variant == "path"
                    ? "DELETE FROM learning_paths WHERE typeof(path_id)='blob' AND path_id=CAST($key AS BLOB);"
                    : "DELETE FROM workspace_values WHERE typeof(key)='blob' AND key=CAST($key AS BLOB);";
                cmd.Parameters.AddWithValue("$key", key);
                Assert.Equal(1, cmd.ExecuteNonQuery());
            }
            Assert.Equal("Original", Assert.Single((await store.ReadAsync(owner)).Snapshot!.References));
        }
        finally { root.Delete(recursive: true); }
    }

    private static LearningSourceOwner MakeOwner(LearningSourceOwnerKind kind,string path,string? lesson,string item)
    {
        Assert.True(LearningSourceOwner.TryCreate(kind,path,lesson,item,out var owner));
        return owner!;
    }
}
