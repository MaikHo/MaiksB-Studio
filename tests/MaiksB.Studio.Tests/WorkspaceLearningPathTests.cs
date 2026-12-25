using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Notes;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

/// <summary>Verifies that named manual learning paths are authoritative and bound to one workspace.</summary>
public sealed class WorkspaceLearningPathTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RenameUsesCoreOperationPersistsAcrossReopenAndAppearsInSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-rename-" + Guid.NewGuid().ToString("N"));
        var snapshotRoot = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-rename-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(snapshotRoot);
        try
        {
            var id = WorkspaceId.Create();
            var otherId = WorkspaceId.Create();
            var operations = new LearningPathOperations();
            var initialSession = await WorkspaceStore.OpenAsync(root, id);
            var initialStore = (IWorkspaceLearningPathStore)initialSession;
            var original = Assert.IsType<WorkspaceLearningPath>(
                (await operations.CreateAsync(id, initialStore, "Original synthetic path")).Path);

            var renamedResult = await operations.RenameAsync(id, initialStore, original.Id, "  Renamed synthetic path  ");
            Assert.Equal(LearningPathOperationStatus.Completed, renamedResult.Status);
            var renamed = Assert.IsType<WorkspaceLearningPath>(renamedResult.Path);
            Assert.Equal(original.Id, renamed.Id);
            Assert.Equal(original.CreatedAtUtc, renamed.CreatedAtUtc);
            Assert.Equal("Renamed synthetic path", renamed.Name);

            var reopenedSession = await WorkspaceStore.OpenAsync(root, id);
            var reopenedStore = (IWorkspaceLearningPathStore)reopenedSession;
            Assert.Equal(renamed, (await operations.GetAsync(id, reopenedStore, original.Id)).Path);

            Assert.Equal(LearningPathOperationStatus.WorkspaceMismatch,
                (await operations.RenameAsync(otherId, reopenedStore, original.Id, "Wrong workspace")).Status);
            Assert.Equal(LearningPathOperationStatus.NotFound,
                (await operations.RenameAsync(id, reopenedStore, Guid.NewGuid().ToString("N"), "Missing")).Status);
            Assert.Equal(LearningPathOperationStatus.InvalidName,
                (await operations.RenameAsync(id, reopenedStore, original.Id, " ")).Status);
            Assert.Equal(LearningPathOperationStatus.InvalidName,
                (await operations.RenameAsync(id, reopenedStore, original.Id,
                    new string('x', WorkspaceLearningPath.MaximumNameLength + 1))).Status);

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.RenameAsync(
                id, reopenedStore, original.Id, "Cancelled", cancellation.Token));
            Assert.Equal(renamed, (await operations.GetAsync(id, reopenedStore, original.Id)).Path);

            var snapshotPath = Path.Combine(snapshotRoot, "workspace.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created, (await new CreateWorkspaceSnapshot().ExecuteAsync(
                id, (IWorkspaceSnapshotStore)reopenedSession, snapshotPath)).Status);
            Assert.Equal(original.Id, ReadString(snapshotPath, "SELECT path_id FROM learning_paths;"));
            Assert.Equal("Renamed synthetic path", ReadString(snapshotPath, "SELECT name FROM learning_paths;"));
            Assert.Equal(10L, ReadLong(snapshotPath, "PRAGMA user_version;"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(snapshotRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task PathsAreIsolatedByWorkspaceAndReadableAfterReopen()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-" + Guid.NewGuid().ToString("N"));
        var snapshotRoot = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(snapshotRoot);
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var operations = new LearningPathOperations();
            var firstSession = await WorkspaceStore.OpenAsync(root, firstId);
            var firstStore = (IWorkspaceLearningPathStore)firstSession;

            var created = await operations.CreateAsync(firstId, firstStore, "  Synthetic algebra  ");
            Assert.Equal(LearningPathOperationStatus.Completed, created.Status);
            var path = Assert.IsType<WorkspaceLearningPath>(created.Path);
            Assert.Equal("Synthetic algebra", path.Name);

            var displayed = await operations.GetAsync(firstId, firstStore, path.Id);
            Assert.Equal(LearningPathOperationStatus.Completed, displayed.Status);
            Assert.Equal(path, displayed.Path);
            Assert.Equal(new[] { path }, (await operations.ListAsync(firstId, firstStore)).Paths);

            var reopenedSession = await WorkspaceStore.OpenAsync(root, firstId);
            var reopenedStore = (IWorkspaceLearningPathStore)reopenedSession;
            var reopened = await operations.GetAsync(firstId, reopenedStore, path.Id);
            Assert.Equal(LearningPathOperationStatus.Completed, reopened.Status);
            Assert.Equal(path, reopened.Path);

            var snapshotPath = Path.Combine(snapshotRoot, "workspace.sqlite");
            var snapshot = await new CreateWorkspaceSnapshot().ExecuteAsync(firstId,
                (IWorkspaceSnapshotStore)reopenedSession, snapshotPath);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshot.Status);
            Assert.Equal(path.Id, ReadString(snapshotPath, "SELECT path_id FROM learning_paths;"));
            Assert.Equal(path.Name, ReadString(snapshotPath, "SELECT name FROM learning_paths;"));

            var secondSession = await WorkspaceStore.OpenAsync(root, secondId);
            var secondStore = (IWorkspaceLearningPathStore)secondSession;
            Assert.Empty((await operations.ListAsync(secondId, secondStore)).Paths);
            Assert.Equal(LearningPathOperationStatus.WorkspaceMismatch,
                (await operations.ListAsync(firstId, secondStore)).Status);

            // Targeted counterprobe: a stale selected identity cannot write through the first workspace's old capability.
            var staleWrite = await operations.CreateAsync(secondId, firstStore, "Must not be stored");
            Assert.Equal(LearningPathOperationStatus.WorkspaceMismatch, staleWrite.Status);
            Assert.Single((await operations.ListAsync(firstId, reopenedStore)).Paths);
            Assert.Empty((await operations.ListAsync(secondId, secondStore)).Paths);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(snapshotRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SchemaSevenWorkspaceUpgradesWithoutLosingAuthoritativeData()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var opened = await WorkspaceStore.OpenAsync(root, id);
            var learningPaths = (IWorkspaceLearningPathStore)opened;
            var created = await new LearningPathOperations().CreateAsync(id, learningPaths, "Synthetic path");
            Assert.Equal(LearningPathOperationStatus.Completed, created.Status);
            var note = Assert.IsType<WorkspaceNote>((await new NoteOperations().CreateAsync(id, opened.Notes,
                "Synthetic note retained through migration")).Note);
            var workspacePath = Path.Combine(root, id.Value, "workspace.sqlite");

            // Recreate the exact pre-feature schema marker and object set. No real user data is used.
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM learning_paths; DROP TABLE learning_paths; ALTER TABLE source_grants DROP COLUMN access_mode; ALTER TABLE source_grants DROP COLUMN generation; ALTER TABLE source_grants DROP COLUMN formats; PRAGMA user_version=7;";
                command.ExecuteNonQuery();
            }

            var migrated = await WorkspaceStore.OpenAsync(root, id);
            Assert.Equal(10L, ReadLong(workspacePath, "PRAGMA user_version;"));
            Assert.Empty(await ((IWorkspaceLearningPathStore)migrated).ListLearningPathsAsync());
            Assert.Equal(note, await migrated.Notes.GetNoteAsync(note.Id));
            Assert.Equal(id.Value, migrated.Id);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SchemaSevenWorkspaceAndIndexPairUpgradesToSchemaEight()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-learning-path-pair-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            _ = await WorkspaceStore.OpenAsync(root, id);
            var workspacePath = Path.Combine(root, id.Value, "workspace.sqlite");
            var indexPath = Path.Combine(root, id.Value, "index.sqlite");

            // Build a synthetic pre-feature pair: schema 7 has no learning-path table in either role.
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DROP TABLE learning_paths; ALTER TABLE source_grants DROP COLUMN access_mode; ALTER TABLE source_grants DROP COLUMN generation; ALTER TABLE source_grants DROP COLUMN formats; PRAGMA user_version=7;";
                command.ExecuteNonQuery();
            }
            using (var connection = SqliteTestConnectionFactory.Open(indexPath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA user_version=7;";
                command.ExecuteNonQuery();
            }

            var migrated = await WorkspaceStore.OpenAsync(root, id);

            Assert.Equal(10L, ReadLong(workspacePath, "PRAGMA user_version;"));
            Assert.Equal(10L, ReadLong(indexPath, "PRAGMA user_version;"));
            Assert.Empty(await ((IWorkspaceLearningPathStore)migrated).ListLearningPathsAsync());
            Assert.Equal(0L, ReadLong(indexPath,
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='learning_paths';"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public void PathNameRejectsEmptyAndOversizedValues()
    {
        Assert.Throws<ArgumentException>(() => WorkspaceLearningPath.Create(" \t "));
        Assert.Throws<ArgumentException>(() => WorkspaceLearningPath.Create(new string('x', WorkspaceLearningPath.MaximumNameLength + 1)));
    }

    private static long ReadLong(string path, string sql)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    private static string ReadString(string path, string sql)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string)command.ExecuteScalar()!;
    }
}
