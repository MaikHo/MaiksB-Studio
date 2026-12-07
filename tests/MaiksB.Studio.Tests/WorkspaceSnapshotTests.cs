using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceSnapshotTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotUsesSqliteBackupForWalAndIncludesOnlyAuthoritativeWorkspaceState()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("profile", "workspace-value");
            var activeId = Guid.NewGuid().ToString("N");
            var disabledId = Guid.NewGuid().ToString("N");
            var activeRoot = Path.Combine(root, "active-source");
            var disabledRoot = Path.Combine(root, "disabled-source");
            Directory.CreateDirectory(activeRoot);
            Directory.CreateDirectory(disabledRoot);
            await store.GrantSourceAsync(activeId, activeRoot);
            await store.GrantSourceAsync(disabledId, disabledRoot);
            await store.DisableSourceAsync(disabledId);
            await store.SetIndexEntryAsync("index-only-secret", "rebuildable-index-value");

            var sourcePath = Path.Combine(root, id.Value, "workspace.sqlite");
            using var walWriter = SqliteTestConnectionFactory.Open(sourcePath);
            using (var command = walWriter.CreateCommand())
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                Assert.Equal("wal", command.ExecuteScalar()?.ToString()?.ToLowerInvariant());
            }
            using var heldReader = walWriter.BeginTransaction(deferred: true);
            using (var command = walWriter.CreateCommand())
            {
                command.Transaction = heldReader;
                command.CommandText = "SELECT value FROM workspace_values WHERE key='profile';";
                Assert.Equal("workspace-value", command.ExecuteScalar());
            }
            await store.SetAsync("wal-committed", "visible-after-backup");
            Assert.True(File.Exists(sourcePath + "-wal"));

            var outputDirectory = Path.Combine(root, "chosen-output");
            Directory.CreateDirectory(outputDirectory);
            var destination = Path.Combine(outputDirectory, "workspace-snapshot.sqlite");
            var result = await new CreateWorkspaceSnapshot().ExecuteAsync(id, (IWorkspaceSnapshotStore)store,
                destination, CancellationToken.None);

            Assert.Equal(WorkspaceSnapshotStatus.Created, result.Status);
            Assert.True(File.Exists(destination));
            Assert.False(File.Exists(destination + "-wal"));
            Assert.False(File.Exists(destination + "-shm"));
            using var snapshot = SqliteTestConnectionFactory.Open(destination, SqliteOpenMode.ReadOnly);
            Assert.Equal(3L, Scalar(snapshot, "PRAGMA user_version;"));
            Assert.Equal(id.Value, Scalar(snapshot, "SELECT id FROM workspace_identity;"));
            Assert.Equal("workspace", Scalar(snapshot, "SELECT kind FROM workspace_identity;"));
            Assert.Equal("workspace-value", Scalar(snapshot, "SELECT value FROM workspace_values WHERE key='profile';"));
            Assert.Equal("visible-after-backup", Scalar(snapshot, "SELECT value FROM workspace_values WHERE key='wal-committed';"));
            Assert.Equal(1L, Convert.ToInt64(Scalar(snapshot, $"SELECT enabled FROM source_grants WHERE source_id='{activeId}';")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(snapshot, $"SELECT enabled FROM source_grants WHERE source_id='{disabledId}';")));
            Assert.Equal(0L, Scalar(snapshot, "SELECT count(*) FROM sqlite_schema WHERE name='index_entries';"));
            Assert.Equal(0L, Scalar(snapshot, "SELECT count(*) FROM sqlite_schema WHERE name LIKE 'search_fts%';"));
            Assert.Equal("rebuildable-index-value", await store.GetIndexEntryAsync("index-only-secret"));
            Assert.Equal("workspace-value", await store.GetAsync("profile"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotRejectsWrongWorkspaceAndWrongRoleWithoutPublishing()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("preserve", "unchanged");
            var destination = Path.Combine(root, "wrong-workspace.sqlite");
            var mismatch = await new CreateWorkspaceSnapshot().ExecuteAsync(WorkspaceId.Create(),
                (IWorkspaceSnapshotStore)store, destination);
            Assert.Equal(WorkspaceSnapshotStatus.WorkspaceMismatch, mismatch.Status);
            Assert.False(File.Exists(destination));

            var indexPath = Path.Combine(root, id.Value, "index.sqlite");
            var sourcePath = store.WorkspaceFilePath;
            var sourceBytes = await File.ReadAllBytesAsync(sourcePath);
            var indexBytes = await File.ReadAllBytesAsync(indexPath);
            var swap = Path.Combine(root, "swap.tmp");
            File.Move(sourcePath, swap);
            File.Move(indexPath, sourcePath);
            File.Move(swap, indexPath);

            var wrongRole = await new CreateWorkspaceSnapshot().ExecuteAsync(id,
                (IWorkspaceSnapshotStore)store, destination);
            Assert.Equal(WorkspaceSnapshotStatus.Failed, wrongRole.Status);
            Assert.False(File.Exists(destination));
            Assert.Equal(indexBytes, await File.ReadAllBytesAsync(sourcePath));
            Assert.Equal(sourceBytes, await File.ReadAllBytesAsync(indexPath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotPreservesExistingTargetAndDoesNotPublishAfterCancellationOrMoveFailure()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("preserve", "source-value");
            var sourcePath = store.WorkspaceFilePath;
            var sourceBefore = await File.ReadAllBytesAsync(sourcePath);
            var useCase = new CreateWorkspaceSnapshot();
            var target = Path.Combine(root, "existing.sqlite");
            var sentinel = new byte[] { 4, 8, 15, 16, 23, 42 };
            await File.WriteAllBytesAsync(target, sentinel);
            var existing = await useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, target);
            Assert.Equal(WorkspaceSnapshotStatus.DestinationExists, existing.Status);
            Assert.Equal(sentinel, await File.ReadAllBytesAsync(target));

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var cancelledPath = Path.Combine(root, "cancelled.sqlite");
            var cancelled = await useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, cancelledPath,
                cancellation.Token);
            Assert.Equal(WorkspaceSnapshotStatus.Cancelled, cancelled.Status);
            Assert.False(File.Exists(cancelledPath));

            // A directory at the selected file path survives copying and validation but rejects publication.
            var invalidFilePath = Path.Combine(root, "cannot-be-a-file");
            Directory.CreateDirectory(invalidFilePath);
            var failure = await useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, invalidFilePath);
            Assert.Equal(WorkspaceSnapshotStatus.Failed, failure.Status);
            Assert.Empty(Directory.GetFiles(root, ".maiksb-snapshot-*.tmp*"));
            Assert.Equal("source-value", await store.GetAsync("preserve"));
            Assert.Equal(sentinel, await File.ReadAllBytesAsync(target));
            Assert.Equal(sourceBefore, await File.ReadAllBytesAsync(sourcePath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-snapshot-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
