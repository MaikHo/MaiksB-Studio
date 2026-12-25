using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceSnapshotTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task PublishedSnapshotHasOwnerOnlyPermissionsOnUnix()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var destination = Path.Combine(NewRoot(), "private.sqlite");
            try
            {
                var result = await new CreateWorkspaceSnapshot().ExecuteAsync(id,
                    (IWorkspaceSnapshotStore)store, destination);

                Assert.Equal(WorkspaceSnapshotStatus.Created, result.Status);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(destination));
            }
            finally { Directory.Delete(Path.GetDirectoryName(destination)!, recursive: true); }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotRejectsEveryPathInsideManagedRootButAllowsNeighboringDirectory()
    {
        var root = NewRoot();
        var neighbor = root + "-neighbor";
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var inCurrentWorkspace = Path.Combine(root, id.Value, "user-named.sqlite");
            var currentRejected = await new CreateWorkspaceSnapshot().ExecuteAsync(id,
                (IWorkspaceSnapshotStore)store, inCurrentWorkspace);
            Assert.Equal(WorkspaceSnapshotStatus.DestinationNotAllowed, currentRejected.Status);
            Assert.False(File.Exists(inCurrentWorkspace));

            var otherWorkspaceDirectory = Path.Combine(root, WorkspaceId.Create().Value);
            Directory.CreateDirectory(otherWorkspaceDirectory);
            var inManagedRoot = Path.Combine(otherWorkspaceDirectory, "user-named.sqlite");

            var rejected = await new CreateWorkspaceSnapshot().ExecuteAsync(id,
                (IWorkspaceSnapshotStore)store, inManagedRoot);

            Assert.Equal(WorkspaceSnapshotStatus.DestinationNotAllowed, rejected.Status);
            Assert.False(File.Exists(inManagedRoot));
            Assert.Empty(Directory.GetFiles(otherWorkspaceDirectory));
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            {
                var caseVariant = Path.Combine(root.ToUpperInvariant(),
                    Path.GetFileName(otherWorkspaceDirectory).ToUpperInvariant(), "case-variant.sqlite");
                Assert.True(Directory.Exists(Path.GetDirectoryName(caseVariant)));
                var caseRejected = await new CreateWorkspaceSnapshot().ExecuteAsync(id,
                    (IWorkspaceSnapshotStore)store, caseVariant);
                Assert.Equal(WorkspaceSnapshotStatus.DestinationNotAllowed, caseRejected.Status);
                Assert.False(File.Exists(caseVariant));
            }

            Directory.CreateDirectory(neighbor);
            var neighboringFile = Path.Combine(neighbor, "snapshot.sqlite");
            var accepted = await new CreateWorkspaceSnapshot().ExecuteAsync(id,
                (IWorkspaceSnapshotStore)store, neighboringFile);

            Assert.Equal(WorkspaceSnapshotStatus.Created, accepted.Status);
            Assert.True(File.Exists(neighboringFile));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            if (Directory.Exists(neighbor)) Directory.Delete(neighbor, recursive: true);
        }
    }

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
            const string bookmarkPath = "notes/snapshot.md";
            var bookmarkRevision = new string('a', 64);
            Assert.True(BookmarkReference.TryCreate(id, disabledId, bookmarkPath, bookmarkRevision, out var bookmark));
            Assert.Equal(BookmarkSaveStatus.Saved, await store.SaveBookmarkAsync(bookmark!));
            await store.DisableSourceAsync(disabledId);
            await store.SetIndexEntryAsync("index-only-secret", "rebuildable-index-value");
            var createdNote = await new NoteOperations().CreateAsync(id, store.Notes, "snapshot note with revision");
            var note = Assert.IsType<WorkspaceNote>(createdNote.Note);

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

            var outputDirectory = root + "-chosen-output";
            Directory.CreateDirectory(outputDirectory);
            var destination = Path.Combine(outputDirectory, "workspace-snapshot.sqlite");
            var result = await new CreateWorkspaceSnapshot().ExecuteAsync(id, (IWorkspaceSnapshotStore)store,
                destination, CancellationToken.None);

            Assert.Equal(WorkspaceSnapshotStatus.Created, result.Status);
            Assert.True(File.Exists(destination));
            Assert.False(File.Exists(destination + "-wal"));
            Assert.False(File.Exists(destination + "-shm"));
            using var snapshot = SqliteTestConnectionFactory.Open(destination, SqliteOpenMode.ReadOnly);
            Assert.Equal(10L, Scalar(snapshot, "PRAGMA user_version;"));
            Assert.Equal(id.Value, Scalar(snapshot, "SELECT id FROM workspace_identity;"));
            Assert.Equal("workspace", Scalar(snapshot, "SELECT kind FROM workspace_identity;"));
            Assert.Equal("workspace-value", Scalar(snapshot, "SELECT value FROM workspace_values WHERE key='profile';"));
            Assert.Equal("visible-after-backup", Scalar(snapshot, "SELECT value FROM workspace_values WHERE key='wal-committed';"));
            Assert.Equal(1L, Convert.ToInt64(Scalar(snapshot, $"SELECT enabled FROM source_grants WHERE source_id='{activeId}';")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(snapshot, $"SELECT enabled FROM source_grants WHERE source_id='{disabledId}';")));
            using (var bookmarkCommand = snapshot.CreateCommand())
            {
                bookmarkCommand.CommandText = "SELECT workspace_id, source_id, relative_path, revision FROM bookmarks;";
                using var bookmarkReader = bookmarkCommand.ExecuteReader();
                Assert.True(bookmarkReader.Read());
                Assert.Equal(id.Value, bookmarkReader.GetString(0));
                Assert.Equal(disabledId, bookmarkReader.GetString(1));
                Assert.Equal(bookmarkPath, bookmarkReader.GetString(2));
                Assert.Equal(bookmarkRevision, bookmarkReader.GetString(3));
                Assert.False(bookmarkReader.Read());
            }
            Assert.Equal(note.Id, Scalar(snapshot, "SELECT note_id FROM notes;"));
            Assert.Equal(note.Content, Scalar(snapshot, "SELECT content FROM notes;"));
            Assert.Equal(note.Revision, Convert.ToInt64(Scalar(snapshot, "SELECT revision FROM notes;")));
            Assert.Equal(0L, Scalar(snapshot, "SELECT count(*) FROM sqlite_schema WHERE name='index_entries';"));
            Assert.Equal(0L, Scalar(snapshot, "SELECT count(*) FROM sqlite_schema WHERE name LIKE 'search_fts%';"));
            Assert.Equal("rebuildable-index-value", await store.GetIndexEntryAsync("index-only-secret"));
            Assert.Equal("workspace-value", await store.GetAsync("profile"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            var outputDirectory = root + "-chosen-output";
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);
        }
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
            var destination = Path.Combine(root + "-output", "wrong-workspace.sqlite");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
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
        finally
        {
            Directory.Delete(root, recursive: true);
            var outputDirectory = root + "-output";
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotPreservesExistingTargetAndDoesNotPublishAfterCancellationOrExistingDirectoryConflict()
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
            var outputDirectory = root + "-output";
            Directory.CreateDirectory(outputDirectory);
            var target = Path.Combine(outputDirectory, "existing.sqlite");
            var sentinel = new byte[] { 4, 8, 15, 16, 23, 42 };
            await File.WriteAllBytesAsync(target, sentinel);
            var existing = await useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, target);
            Assert.Equal(WorkspaceSnapshotStatus.DestinationExists, existing.Status);
            Assert.Equal(sentinel, await File.ReadAllBytesAsync(target));

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var cancelledPath = Path.Combine(outputDirectory, "cancelled.sqlite");
            var cancelled = await useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, cancelledPath,
                cancellation.Token);
            Assert.Equal(WorkspaceSnapshotStatus.Cancelled, cancelled.Status);
            Assert.False(File.Exists(cancelledPath));

            // A directory at the selected file path survives copying and validation but rejects publication.
            var invalidFilePath = Path.Combine(outputDirectory, "cannot-be-a-file");
            Directory.CreateDirectory(invalidFilePath);
            var failure = await useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, invalidFilePath);
            Assert.Equal(WorkspaceSnapshotStatus.DestinationExists, failure.Status);
            Assert.Empty(Directory.GetFiles(outputDirectory, ".maiksb-snapshot-*.tmp*"));
            Assert.Equal("source-value", await store.GetAsync("preserve"));
            Assert.Equal(sentinel, await File.ReadAllBytesAsync(target));
            Assert.Equal(sourceBefore, await File.ReadAllBytesAsync(sourcePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            var outputDirectory = root + "-output";
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ConcurrentSnapshotsToSameTargetPublishExactlyOneValidatedDatabaseAndCleanStaging()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("synthetic", "complete workspace snapshot");
            var outputDirectory = root + "-concurrent-output";
            Directory.CreateDirectory(outputDirectory);
            var target = Path.Combine(outputDirectory, "one-winner.sqlite");
            using var barrier = new Barrier(2);
            store.SnapshotValidatedCheckpointOverride = () =>
            {
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("Both validated snapshots did not reach publication.");
            };

            var useCase = new CreateWorkspaceSnapshot();
            var first = useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, target);
            var second = useCase.ExecuteAsync(id, (IWorkspaceSnapshotStore)store, target);
            var outcomes = await Task.WhenAll(first, second);

            Assert.Single(outcomes, result => result.Status == WorkspaceSnapshotStatus.Created);
            Assert.Single(outcomes, result => result.Status == WorkspaceSnapshotStatus.DestinationExists);
            Assert.True(File.Exists(target));
            WorkspaceDatabaseFiles.ValidateWorkspaceSnapshotReadOnly(target, id);
            using (var snapshot = SqliteTestConnectionFactory.Open(target, SqliteOpenMode.ReadOnly))
            {
                Assert.Equal("ok", Scalar(snapshot, "PRAGMA integrity_check;")?.ToString());
                Assert.Equal(id.Value, Scalar(snapshot, "SELECT id FROM workspace_identity;"));
                Assert.Equal("complete workspace snapshot", Scalar(snapshot,
                    "SELECT value FROM workspace_values WHERE key='synthetic';"));
            }
            Assert.Empty(Directory.GetFiles(outputDirectory, ".maiksb-snapshot-*.tmp*"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            var outputDirectory = root + "-concurrent-output";
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);
        }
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
