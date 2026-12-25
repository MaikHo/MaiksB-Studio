using System.Text.Json;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class LearningPathExportSnapshotTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ReopenedWorkspaceExportsOnlySelectedTreeAndAllItsManualData()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(root, id);
            var path = await AddPath(live, id, "Selected", "Only selected source");
            var other = await AddPath(live, id, "Foreign path", "Never exported");
            var reopened = await WorkspaceStore.OpenAsync(root, id);
            var cap = (IWorkspaceLearningPathExportStore)reopened;
            var result = await WorkspaceLearningPathExport.PrepareAsync(id, cap, path.Id);
            Assert.Equal(LearningPathExportStatus.Ready, result.Status);
            using var document = JsonDocument.Parse(result.Json!);
            var json = document.RootElement;
            Assert.Equal(path.Id, json.GetProperty("path").GetProperty("id").GetString());
            Assert.True(json.GetProperty("lessons")[0].GetProperty("isCompleted").GetBoolean());
            Assert.Single(json.GetProperty("exercises").EnumerateArray());
            Assert.Single(json.GetProperty("flashcards").EnumerateArray());
            Assert.Single(json.GetProperty("attempts").EnumerateArray());
            Assert.Equal(4, json.GetProperty("sourceReferences").GetArrayLength());
            Assert.Contains("Only selected source", result.Json, StringComparison.Ordinal);
            Assert.DoesNotContain("Never exported", result.Json, StringComparison.Ordinal);
            Assert.DoesNotContain(other.Id, result.Json, StringComparison.Ordinal);
            Assert.Equal(result.Json, (await WorkspaceLearningPathExport.PrepareAsync(id, cap, path.Id)).Json);
            Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.SelectionMismatch),
                await WorkspaceLearningPathExport.PrepareAsync(WorkspaceId.Create(), cap, path.Id));
            Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.NotFound),
                await WorkspaceLearningPathExport.PrepareAsync(id, cap, WorkspaceLearningPath.Create("Missing").Id));
            Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.Cancelled),
                await WorkspaceLearningPathExport.PrepareAsync(id, cap, path.Id, new CancellationToken(true)));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("path")]
    [InlineData("lesson")]
    [InlineData("exercise")]
    [InlineData("flashcard")]
    [InlineData("references")]
    public async Task BlobAliasCannotBeSilentlyOmittedFromExport(string kind)
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var live = await WorkspaceStore.OpenAsync(Directory.CreateDirectory(Path.Combine(root, "managed")).FullName, id);
            var path = await AddPath(live, id, "Path", "A reference");
            var cap = (IWorkspaceLearningPathFileExportStore)live;
            var prepared = await cap.PrepareAsync(path.Id);
            Assert.Equal(LearningPathExportStatus.Ready, prepared.Status);
            using (var conn = SqliteTestConnectionFactory.Open(live.WorkspaceFilePath, SqliteOpenMode.ReadWrite))
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = kind == "path"
                    ? "INSERT INTO learning_paths(path_id,name,created_utc_ticks) SELECT CAST(path_id AS BLOB),name,created_utc_ticks FROM learning_paths WHERE path_id=$key;"
                    : "INSERT INTO workspace_values(key,value) SELECT CAST(key AS BLOB),value FROM workspace_values WHERE key LIKE $key;";
                cmd.Parameters.AddWithValue("$key", kind switch {
                    "path" => path.Id, "references" => "learning.source-refs.v1:path:" + path.Id,
                    _ => "learning." + kind + ".v1:%" });
                Assert.Equal(1, cmd.ExecuteNonQuery());
            }
            Assert.Equal(new LearningPathExportPayload(LearningPathExportStatus.Unavailable), await cap.PrepareAsync(path.Id));
            var target = Path.Combine(root, "never.json");
            Assert.Equal(LearningPathFileExportStatus.Failed,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, target));
            Assert.False(File.Exists(target));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task PublishesExactSelectedJsonWithoutTouchingStoredDataOrExistingDestination()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(Directory.CreateDirectory(Path.Combine(root, "managed")).FullName, id);
            var path = await AddPath(store, id, "Selected", "Only selected source");
            await AddPath(store, id, "Other", "Never exported");
            var cap = (IWorkspaceLearningPathFileExportStore)store;
            var prepared = await cap.PrepareAsync(path.Id);
            var destination = Path.Combine(root, "selected.json");
            var unchanged = await File.ReadAllBytesAsync(store.WorkspaceFilePath);
            Assert.Equal(LearningPathFileExportStatus.Exported,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, destination));
            Assert.Equal(prepared.Json, await File.ReadAllTextAsync(destination));
            Assert.Equal(unchanged, await File.ReadAllBytesAsync(store.WorkspaceFilePath));
            Assert.Equal(LearningPathFileExportStatus.DestinationExists,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, destination));
            Assert.Equal(prepared.Json, await File.ReadAllTextAsync(destination));
            Assert.Empty(Directory.GetFiles(root, ".maiksb-learning-export-*.tmp"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RejectsWrongWorkspaceManagedSourcesRelativeAndWrongExtension()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var managed = Directory.CreateDirectory(Path.Combine(root, "managed")).FullName;
            var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            var store = await WorkspaceStore.OpenAsync(managed, id);
            var path = await AddPath(store, id, "Selected", "Literal source");
            var cap = (IWorkspaceLearningPathFileExportStore)store;
            var prepared = await cap.PrepareAsync(path.Id);
            var grantId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(grantId, source);
            var destination = Path.Combine(root, "never.json");
            Task<LearningPathFileExportStatus> Export(string target) =>
                WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, target);
            Assert.Equal(LearningPathFileExportStatus.SelectionMismatch,
                await WorkspaceLearningPathFileExport.ExecuteAsync(WorkspaceId.Create(), cap, path.Id, prepared, destination));
            Assert.Equal(LearningPathFileExportStatus.DestinationNotAllowed, await Export(Path.Combine(managed, "never.json")));
            Assert.Equal(LearningPathFileExportStatus.DestinationNotAllowed, await Export(Path.Combine(source, "never.json")));
            await store.DisableSourceAsync(grantId);
            Assert.Equal(LearningPathFileExportStatus.DestinationNotAllowed, await Export(Path.Combine(source, "never.json")));
            Assert.Equal(LearningPathFileExportStatus.Failed, await Export("relative.json"));
            Assert.Equal(LearningPathFileExportStatus.Failed, await Export(Path.Combine(root, "never.md")));
            Assert.Empty(Directory.GetFiles(root));
            Assert.Empty(Directory.GetFiles(source));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RejectsStaleWrongMissingTamperedOrCancelledSnapshotWithoutPublication()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(Directory.CreateDirectory(Path.Combine(root, "managed")).FullName, id);
            var path = await AddPath(store, id, "Selected", "A reference");
            var other = await AddPath(store, id, "Other", "Other reference");
            var cap = (IWorkspaceLearningPathFileExportStore)store;
            var prepared = await cap.PrepareAsync(path.Id);
            var target = Path.Combine(root, "never.json");
            Assert.Equal(LearningPathFileExportStatus.Conflict,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, other.Id, prepared, target));
            Assert.Equal(LearningPathFileExportStatus.NotFound,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, WorkspaceLearningPath.Create("Missing").Id, prepared, target));
            Assert.Equal(LearningPathFileExportStatus.Conflict,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared with { Json = "{}" }, target));
            Assert.True(await store.UpdateLearningPathAsync(path.Rename("Renamed")));
            Assert.Equal(LearningPathFileExportStatus.Conflict,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, target));
            prepared = await cap.PrepareAsync(path.Id);
            Assert.Equal(LearningPathFileExportStatus.Cancelled,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, target, new CancellationToken(true)));
            using var cancel = new CancellationTokenSource();
            store.LearningPathExportStagedCheckpointOverride = () => cancel.Cancel();
            Assert.Equal(LearningPathFileExportStatus.Cancelled,
                await WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, path.Id, prepared, target, cancel.Token));
            Assert.Empty(Directory.GetFiles(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CompetingPublicationsLeaveExactlyOneCompleteWinner()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(Directory.CreateDirectory(Path.Combine(root, "managed")).FullName, id);
            var first = await AddPath(store, id, "First", "First reference");
            var second = await AddPath(store, id, "Second", "Second reference");
            var cap = (IWorkspaceLearningPathFileExportStore)store;
            var a = await cap.PrepareAsync(first.Id);
            var b = await cap.PrepareAsync(second.Id);
            var target = Path.Combine(root, "winner.json");
            using var barrier = new Barrier(2);
            store.LearningPathExportStagedCheckpointOverride = () =>
            {
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("Both complete stages must exist before publication.");
            };
            var results = await Task.WhenAll(
                WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, first.Id, a, target),
                WorkspaceLearningPathFileExport.ExecuteAsync(id, cap, second.Id, b, target));
            Assert.Single(results, x => x == LearningPathFileExportStatus.Exported);
            Assert.Single(results, x => x == LearningPathFileExportStatus.DestinationExists);
            Assert.Equal(results[0] == LearningPathFileExportStatus.Exported ? a.Json : b.Json, await File.ReadAllTextAsync(target));
            Assert.Empty(Directory.GetFiles(root, ".maiksb-learning-export-*.tmp"));
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task<WorkspaceLearningPath> AddPath(WorkspaceStore store, WorkspaceId id, string name, string cite)
    {
        var path = WorkspaceLearningPath.Create(name);
        var lesson = WorkspaceLearningLesson.Create(path.Id, "Lesson").WithCompletion(true);
        var exercise = WorkspaceLearningExercise.Create(lesson.Id, "Question", "Hint");
        var card = WorkspaceLearningFlashcard.Create(lesson.Id, "Front", "Back");
        await store.CreateLearningPathAsync(path);
        await store.CreateLessonAsync(lesson);
        await store.CreateExerciseAsync(exercise);
        await store.CreateFlashcardAsync(card);
        var attempt = WorkspaceLearningExerciseAttempt.Create(id, exercise, LearningExerciseAttemptOutcome.Correct,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        Assert.Equal(LearningExerciseAttemptWriteStatus.Completed,
            (await ((IWorkspaceLearningExerciseAttemptStore)store).CreateAsync(attempt)).Status);
        Assert.True(LearningSourceOwner.TryCreate(LearningSourceOwnerKind.Path, path.Id, null, path.Id, out var owner));
        var sourceStore = (IWorkspaceLearningSourceReferenceStore)store;
        var baseline = (await sourceStore.ReadAsync(owner!)).Snapshot!;
        Assert.Equal(LearningSourceReferenceStatus.Completed,
            (await new LearningSourceReferenceOperations().SaveAsync(id, sourceStore, baseline, [cite])).Status);
        return path;
    }

    private static string NewRoot()
    {
        var temp = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp") ? "/private/tmp" : Path.GetTempPath();
        var root = Path.Combine(temp, "maiksb-learning-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        MarkdownSourceScanner.ValidateExplicitRoot(root);
        return root;
    }
}
