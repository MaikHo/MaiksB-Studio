using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

/// <summary>Verifies the on-disk contract for supported per-file schema upgrades.</summary>
public sealed class WorkspaceMigrationTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task VersionSixNotesGainOptionalReferenceAndDeniedCommitRollsBackAndRetries()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            CreateVersionFiveWorkspace(workspacePath, id, Guid.NewGuid().ToString("N"), "20000000000000000000000000000003");
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "ALTER TABLE notes ADD COLUMN revision INTEGER NOT NULL DEFAULT 0 CHECK(revision >= 0); PRAGMA user_version=6;";
                command.ExecuteNonQuery();
            }
            CreateVersionFiveIndex(indexPath, id);
            using (var connection = SqliteTestConnectionFactory.Open(indexPath))
            using (var command = connection.CreateCommand()) { command.CommandText = "PRAGMA user_version=6;"; command.ExecuteNonQuery(); }

            var store = await WorkspaceStore.OpenAsync(root, id);
            Assert.Equal(10, ReadVersion(workspacePath));
            Assert.Equal(10, ReadVersion(indexPath));
            var note = Assert.Single(await store.Notes.ListNotesAsync());
            Assert.Equal("v5 note survives", note.Content);
            Assert.Equal(0, note.Revision);
            Assert.Null(note.SourceReference);

            var retryId = WorkspaceId.Create();
            var retryDirectory = Path.Combine(root, retryId.Value);
            Directory.CreateDirectory(retryDirectory);
            var retryPath = Path.Combine(retryDirectory, "workspace.sqlite");
            CreateVersionFiveWorkspace(retryPath, retryId, Guid.NewGuid().ToString("N"), "20000000000000000000000000000004");
            using (var connection = SqliteTestConnectionFactory.Open(retryPath))
            using (var command = connection.CreateCommand())
            { command.CommandText = "ALTER TABLE notes ADD COLUMN revision INTEGER NOT NULL DEFAULT 0 CHECK(revision >= 0); PRAGMA user_version=6;"; command.ExecuteNonQuery(); }
            var observedCommit = false;
            using (var connection = SqliteTestConnectionFactory.Open(retryPath))
            {
                var authorizer = new SQLitePCL.strdelegate_authorizer((_, action, first, second, _, _) =>
                {
                    if (action == SQLitePCL.raw.SQLITE_TRANSACTION && first == "COMMIT" && observedCommit)
                        return SQLitePCL.raw.SQLITE_DENY;
                    if (action == SQLitePCL.raw.SQLITE_PRAGMA && first == "user_version" && second == "10") observedCommit = true;
                    return SQLitePCL.raw.SQLITE_OK;
                });
                Assert.Equal(SQLitePCL.raw.SQLITE_OK, SQLitePCL.raw.sqlite3_set_authorizer(connection.Handle, authorizer, null));
                Assert.Throws<WorkspaceDatabaseException>(() => WorkspaceDatabaseFiles.Initialize(connection, retryId,
                    WorkspaceDatabaseFiles.DatabaseKind.Workspace));
            }
            Assert.Equal(6, ReadVersion(retryPath));
            Assert.DoesNotContain("source_workspace_id", ReadColumns(retryPath, "notes"));
            var recovered = await WorkspaceStore.OpenAsync(root, retryId);
            Assert.Equal(10, ReadVersion(retryPath));
            Assert.Null(Assert.Single(await recovered.Notes.ListNotesAsync()).SourceReference);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Trait("Suite", "Integration")]
    public async Task RecognizedLegacyPairMigratesBothRolesAndPreservesStoredValues(int version)
    {
        var dataRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(dataRoot, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            CreateLegacyDatabase(workspacePath, id, "workspace", version, "profile", "preserved-authority");
            CreateLegacyDatabase(indexPath, id, "index", version, "old-index-entry", "preserved-derived-entry");

            var store = await WorkspaceStore.OpenAsync(dataRoot, id);

            Assert.Equal("preserved-authority", await store.GetAsync("profile"));
            Assert.Equal("preserved-derived-entry", await store.GetIndexEntryAsync("old-index-entry"));
            AssertMigratedRole(workspacePath, id, "workspace");
            AssertMigratedRole(indexPath, id, "index");
            Assert.True(ObjectExists(workspacePath, "source_grants"));
            Assert.True(ObjectExists(workspacePath, "bookmarks"));
            Assert.True(ObjectExists(indexPath, "search_fts"));

            var sourceId = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(sourceRoot);
            await store.GrantSourceAsync(sourceId, sourceRoot);
            store = await WorkspaceStore.OpenAsync(dataRoot, id);

            Assert.Equal("preserved-authority", await store.GetAsync("profile"));
            Assert.Equal("preserved-derived-entry", await store.GetIndexEntryAsync("old-index-entry"));
            var grant = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, CancellationToken.None));
            Assert.Equal(sourceId, grant.SourceId);
            Assert.Equal(Path.GetFullPath(sourceRoot), grant.Root);
            Assert.True(grant.IsEnabled);
            AssertMigratedRole(workspacePath, id, "workspace");
            AssertMigratedRole(indexPath, id, "index");
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task CurrentReferencePairRetainsRolesAuthorityGrantAndIndexAcrossReopen()
    {
        var dataRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            Directory.CreateDirectory(sourceRoot);
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(dataRoot, id);
            await store.SetAsync("authoritative", "keep-this-value");
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, sourceRoot);
            await store.SetIndexEntryAsync("derived", "keep-this-index-value");
            var workspacePath = Path.Combine(dataRoot, id.Value, "workspace.sqlite");
            var indexPath = Path.Combine(dataRoot, id.Value, "index.sqlite");

            store = await WorkspaceStore.OpenAsync(dataRoot, id);

            Assert.Equal("keep-this-value", await store.GetAsync("authoritative"));
            Assert.Equal("keep-this-index-value", await store.GetIndexEntryAsync("derived"));
            var grant = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, CancellationToken.None));
            Assert.Equal(sourceId, grant.SourceId);
            Assert.Equal(Path.GetFullPath(sourceRoot), grant.Root);
            Assert.True(grant.IsEnabled);
            AssertMigratedRole(workspacePath, id, "workspace");
            AssertMigratedRole(indexPath, id, "index");
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task VersionThreePairAddsAuthoritativeBookmarkAndNoteTablesAndPreservesExistingData()
    {
        var dataRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            Directory.CreateDirectory(sourceRoot);
            var id = WorkspaceId.Create();
            var directory = Path.Combine(dataRoot, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            CreateLegacyDatabase(workspacePath, id, "workspace", 2, "profile", "schema-three-value");
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TABLE source_grants (source_id TEXT PRIMARY KEY NOT NULL, root TEXT NOT NULL, enabled INTEGER NOT NULL CHECK(enabled IN (0,1))); " +
                                      "INSERT INTO source_grants(source_id,root,enabled) VALUES($source,$root,1); PRAGMA user_version=3;";
                command.Parameters.AddWithValue("$source", Guid.NewGuid().ToString("N"));
                command.Parameters.AddWithValue("$root", sourceRoot);
                command.ExecuteNonQuery();
            }
            CreateLegacyDatabase(indexPath, id, "index", 2, "old-index", "derived-value");
            using (var connection = SqliteTestConnectionFactory.Open(indexPath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED, relative_path UNINDEXED, revision UNINDEXED, content, tokenize='unicode61'); PRAGMA user_version=3;";
                command.ExecuteNonQuery();
            }

            var store = await WorkspaceStore.OpenAsync(dataRoot, id);

            Assert.Equal("schema-three-value", await store.GetAsync("profile"));
            Assert.Equal("derived-value", await store.GetIndexEntryAsync("old-index"));
            Assert.Equal(10, ReadVersion(workspacePath));
            Assert.Equal(10, ReadVersion(indexPath));
            Assert.True(ObjectExists(workspacePath, "bookmarks"));
            Assert.True(ObjectExists(workspacePath, "notes"));
            Assert.False(ObjectExists(indexPath, "bookmarks"));
            Assert.False(ObjectExists(indexPath, "notes"));
            Assert.Equal(1L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM source_grants WHERE enabled=1;"));
            Assert.Equal(0L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM bookmarks;"));

            store = await WorkspaceStore.OpenAsync(dataRoot, id);
            Assert.Equal("schema-three-value", await store.GetAsync("profile"));
            Assert.Equal(1L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM source_grants WHERE enabled=1;"));
            Assert.Equal(10, ReadVersion(workspacePath));
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task VersionFourPairAddsNotesAndMigrationCommitDenialRollsBackCompletely()
    {
        var dataRoot = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(dataRoot, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            var sourceId = Guid.NewGuid().ToString("N");
            CreateVersionFourWorkspace(workspacePath, id, sourceId);
            CreateVersionFourIndex(indexPath, id);

            var store = await WorkspaceStore.OpenAsync(dataRoot, id);
            Assert.Equal("retained-v4-authority", await store.GetAsync("profile"));
            Assert.Equal("retained-v4-index", await store.GetIndexEntryAsync("index-key"));
            Assert.Equal(1L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM source_grants WHERE source_id='" + sourceId + "';"));
            Assert.Equal(1L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM bookmarks;"));
            Assert.Equal(10, ReadVersion(workspacePath));
            Assert.Equal(10, ReadVersion(indexPath));
            Assert.True(ObjectExists(workspacePath, "notes"));
            Assert.False(ObjectExists(indexPath, "notes"));

            var rollbackId = WorkspaceId.Create();
            var rollbackDirectory = Path.Combine(dataRoot, rollbackId.Value);
            Directory.CreateDirectory(rollbackDirectory);
            var rollbackPath = Path.Combine(rollbackDirectory, "workspace.sqlite");
            CreateVersionFourWorkspace(rollbackPath, rollbackId, Guid.NewGuid().ToString("N"));
            var observedCreate = false;
            var observedVersion = false;
            var deniedCommit = false;
            using (var connection = SqliteTestConnectionFactory.Open(rollbackPath))
            {
                var authorizer = new SQLitePCL.strdelegate_authorizer((_, action, first, second, _, _) =>
                {
                    if (action == SQLitePCL.raw.SQLITE_CREATE_TABLE && first == "notes") observedCreate = true;
                    if (action == SQLitePCL.raw.SQLITE_PRAGMA && first == "user_version" && second == "10") observedVersion = true;
                    if (action == SQLitePCL.raw.SQLITE_TRANSACTION && first == "COMMIT" && observedCreate && observedVersion)
                    {
                        deniedCommit = true;
                        return SQLitePCL.raw.SQLITE_DENY;
                    }
                    return SQLitePCL.raw.SQLITE_OK;
                });
                Assert.Equal(SQLitePCL.raw.SQLITE_OK,
                    SQLitePCL.raw.sqlite3_set_authorizer(connection.Handle, authorizer, null));
                Assert.Throws<WorkspaceDatabaseException>(() => WorkspaceDatabaseFiles.Initialize(
                    connection, rollbackId, WorkspaceDatabaseFiles.DatabaseKind.Workspace));
            }

            Assert.True(deniedCommit);
            Assert.Equal(4, ReadVersion(rollbackPath));
            Assert.False(ObjectExists(rollbackPath, "notes"));
            Assert.Equal(1L, ReadScalar(rollbackPath, "SELECT COUNT(*) FROM bookmarks;"));
            Assert.Equal("retained-v4-authority", ReadLegacyValue(rollbackPath, "workspace_values", "profile"));

            var recovered = await WorkspaceStore.OpenAsync(dataRoot, rollbackId);
            Assert.Equal("retained-v4-authority", await recovered.GetAsync("profile"));
            Assert.Equal(10, ReadVersion(rollbackPath));
            Assert.True(ObjectExists(rollbackPath, "notes"));
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task VersionFiveNotesGainRevisionWithoutLosingDataAndCommitDenialRecovers()
    {
        var dataRoot = NewRoot();
        var snapshotDirectory = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(dataRoot, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            var noteId = "20000000000000000000000000000001";
            var sourceId = Guid.NewGuid().ToString("N");
            CreateVersionFiveWorkspace(workspacePath, id, sourceId, noteId);
            CreateVersionFiveIndex(indexPath, id);

            var migrated = await WorkspaceStore.OpenAsync(dataRoot, id);
            Assert.Equal("retained-v5-authority", await migrated.GetAsync("profile"));
            Assert.Equal("retained-v5-index", await migrated.GetIndexEntryAsync("index-key"));
            Assert.Equal(10, ReadVersion(workspacePath));
            Assert.Equal(10, ReadVersion(indexPath));
            AssertMigratedRole(workspacePath, id, "workspace");
            AssertMigratedRole(indexPath, id, "index");
            Assert.Equal(1L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM source_grants WHERE source_id='" + sourceId + "';"));
            Assert.Equal(1L, ReadScalar(workspacePath, "SELECT COUNT(*) FROM bookmarks;"));
            var preserved = Assert.Single(await migrated.Notes.ListNotesAsync());
            Assert.Equal(noteId, preserved.Id);
            Assert.Equal("v5 note survives", preserved.Content);
            Assert.Equal(639009090000000000L, preserved.CreatedAtUtc.UtcTicks);
            Assert.Equal(639009090000000000L, preserved.UpdatedAtUtc.UtcTicks);
            Assert.Equal(0L, preserved.Revision);

            var snapshotPath = Path.Combine(snapshotDirectory, "migrated-v6.sqlite");
            Assert.Equal(WorkspaceSnapshotStatus.Created,
                (await new CreateWorkspaceSnapshot().ExecuteAsync(id, (IWorkspaceSnapshotStore)migrated, snapshotPath)).Status);
            Assert.Equal(10L, ReadScalar(snapshotPath, "PRAGMA user_version;"));
            Assert.Equal(noteId, ReadStringScalar(snapshotPath, "SELECT note_id FROM notes;"));
            Assert.Equal(0L, ReadScalar(snapshotPath, "SELECT revision FROM notes WHERE note_id='" + noteId + "';"));

            var rollbackId = WorkspaceId.Create();
            var rollbackDirectory = Path.Combine(dataRoot, rollbackId.Value);
            Directory.CreateDirectory(rollbackDirectory);
            var rollbackPath = Path.Combine(rollbackDirectory, "workspace.sqlite");
            var rollbackNoteId = "20000000000000000000000000000002";
            CreateVersionFiveWorkspace(rollbackPath, rollbackId, Guid.NewGuid().ToString("N"), rollbackNoteId);
            var observedAlter = false;
            var observedVersion = false;
            var deniedCommit = false;
            using (var connection = SqliteTestConnectionFactory.Open(rollbackPath))
            {
                var authorizer = new SQLitePCL.strdelegate_authorizer((_, action, first, second, _, _) =>
                {
                    if (action == SQLitePCL.raw.SQLITE_ALTER_TABLE && second == "notes") observedAlter = true;
                    if (action == SQLitePCL.raw.SQLITE_PRAGMA && first == "user_version" && second == "10") observedVersion = true;
                    if (action == SQLitePCL.raw.SQLITE_TRANSACTION && first == "COMMIT" && observedAlter && observedVersion)
                    {
                        deniedCommit = true;
                        return SQLitePCL.raw.SQLITE_DENY;
                    }
                    return SQLitePCL.raw.SQLITE_OK;
                });
                Assert.Equal(SQLitePCL.raw.SQLITE_OK,
                    SQLitePCL.raw.sqlite3_set_authorizer(connection.Handle, authorizer, null));
                Assert.Throws<WorkspaceDatabaseException>(() => WorkspaceDatabaseFiles.Initialize(
                    connection, rollbackId, WorkspaceDatabaseFiles.DatabaseKind.Workspace));
            }

            Assert.True(deniedCommit);
            Assert.Equal(5, ReadVersion(rollbackPath));
            Assert.DoesNotContain("revision", ReadColumns(rollbackPath, "notes"));
            Assert.Equal(rollbackNoteId, ReadStringScalar(rollbackPath, "SELECT note_id FROM notes;"));
            Assert.Equal("v5 note survives", ReadStringScalar(rollbackPath, "SELECT content FROM notes;"));
            Assert.Equal("retained-v5-authority", ReadLegacyValue(rollbackPath, "workspace_values", "profile"));

            var recovered = await WorkspaceStore.OpenAsync(dataRoot, rollbackId);
            Assert.Equal(10, ReadVersion(rollbackPath));
            var recoveredNote = Assert.Single(await recovered.Notes.ListNotesAsync());
            Assert.Equal(rollbackNoteId, recoveredNote.Id);
            Assert.Equal("v5 note survives", recoveredNote.Content);
            Assert.Equal(0L, recoveredNote.Revision);
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(snapshotDirectory, recursive: true);
        }
    }

    private static void CreateVersionFiveWorkspace(string path, WorkspaceId id, string sourceId, string noteId)
    {
        using var connection = SqliteTestConnectionFactory.Open(path);
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL,kind TEXT NOT NULL); " +
                              "INSERT INTO workspace_identity(id,kind) VALUES($id,'workspace'); " +
                              "CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL,value TEXT NOT NULL); " +
                              "INSERT INTO workspace_values(key,value) VALUES('profile','retained-v5-authority'); " +
                              "CREATE TABLE source_grants(source_id TEXT PRIMARY KEY NOT NULL,root TEXT NOT NULL,enabled INTEGER NOT NULL CHECK(enabled IN (0,1))); " +
                              "INSERT INTO source_grants(source_id,root,enabled) VALUES($source,'/synthetic/v5-root',1); " +
                              "CREATE TABLE bookmarks(workspace_id TEXT NOT NULL,source_id TEXT NOT NULL,relative_path TEXT NOT NULL,revision TEXT NOT NULL,PRIMARY KEY(workspace_id,source_id,relative_path)); " +
                              "INSERT INTO bookmarks(workspace_id,source_id,relative_path,revision) VALUES($id,$source,'v5.md','" + new string('b', 64) + "'); " +
                              "CREATE TABLE notes(note_id TEXT PRIMARY KEY NOT NULL,content TEXT NOT NULL CHECK(length(content)<=1000000),created_utc_ticks INTEGER NOT NULL,updated_utc_ticks INTEGER NOT NULL CHECK(updated_utc_ticks>=created_utc_ticks)); " +
                              "INSERT INTO notes(note_id,content,created_utc_ticks,updated_utc_ticks) VALUES($note,'v5 note survives',639009090000000000,639009090000000000); " +
                              "PRAGMA user_version=5;";
        command.Parameters.AddWithValue("$id", id.Value);
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$note", noteId);
        command.ExecuteNonQuery();
    }

    private static void CreateVersionFiveIndex(string path, WorkspaceId id)
    {
        using var connection = SqliteTestConnectionFactory.Open(path);
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL,kind TEXT NOT NULL); " +
                              "INSERT INTO workspace_identity(id,kind) VALUES($id,'index'); " +
                              "CREATE TABLE index_entries(key TEXT PRIMARY KEY NOT NULL,value TEXT NOT NULL); " +
                              "INSERT INTO index_entries(key,value) VALUES('index-key','retained-v5-index'); " +
                              "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED,relative_path UNINDEXED,revision UNINDEXED,content,tokenize='unicode61'); " +
                              "PRAGMA user_version=5;";
        command.Parameters.AddWithValue("$id", id.Value);
        command.ExecuteNonQuery();
    }

    private static void CreateVersionFourWorkspace(string path, WorkspaceId id, string sourceId)
    {
        using var connection = SqliteTestConnectionFactory.Open(path);
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL,kind TEXT NOT NULL); " +
                              "INSERT INTO workspace_identity(id,kind) VALUES($id,'workspace'); " +
                              "CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL,value TEXT NOT NULL); " +
                              "INSERT INTO workspace_values(key,value) VALUES('profile','retained-v4-authority'); " +
                              "CREATE TABLE source_grants(source_id TEXT PRIMARY KEY NOT NULL,root TEXT NOT NULL,enabled INTEGER NOT NULL CHECK(enabled IN (0,1))); " +
                              "INSERT INTO source_grants(source_id,root,enabled) VALUES($source,'/synthetic/root',1); " +
                              "CREATE TABLE bookmarks(workspace_id TEXT NOT NULL,source_id TEXT NOT NULL,relative_path TEXT NOT NULL,revision TEXT NOT NULL,PRIMARY KEY(workspace_id,source_id,relative_path)); " +
                              "INSERT INTO bookmarks(workspace_id,source_id,relative_path,revision) VALUES($id,$source,'note.md',$revision); " +
                              "PRAGMA user_version=4;";
        command.Parameters.AddWithValue("$id", id.Value);
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$revision", new string('a', 64));
        command.ExecuteNonQuery();
    }

    private static void CreateVersionFourIndex(string path, WorkspaceId id)
    {
        using var connection = SqliteTestConnectionFactory.Open(path);
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL,kind TEXT NOT NULL); " +
                              "INSERT INTO workspace_identity(id,kind) VALUES($id,'index'); " +
                              "CREATE TABLE index_entries(key TEXT PRIMARY KEY NOT NULL,value TEXT NOT NULL); " +
                              "INSERT INTO index_entries(key,value) VALUES('index-key','retained-v4-index'); " +
                              "CREATE VIRTUAL TABLE search_fts USING fts5(source_id UNINDEXED,relative_path UNINDEXED,revision UNINDEXED,content,tokenize='unicode61'); " +
                              "PRAGMA user_version=4;";
        command.Parameters.AddWithValue("$id", id.Value);
        command.ExecuteNonQuery();
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task PairPreflightRejectsNewerIndexBeforeChangingLegacyWorkspace()
    {
        var dataRoot = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(dataRoot, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            CreateLegacyDatabase(workspacePath, id, "workspace", 1, "profile", "still-v1");
            CreateFutureDatabase(indexPath, 42);
            var workspaceBefore = await File.ReadAllBytesAsync(workspacePath);
            var indexBefore = await File.ReadAllBytesAsync(indexPath);

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(dataRoot, id));

            Assert.Equal(workspaceBefore, await File.ReadAllBytesAsync(workspacePath));
            Assert.Equal(indexBefore, await File.ReadAllBytesAsync(indexPath));
            Assert.Equal(1, ReadVersion(workspacePath));
            Assert.False(ObjectExists(workspacePath, "source_grants"));
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task MixedVersionPairResumesWhenWorkspaceRoleAlreadyReachedVersionFour()
    {
        var dataRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            Directory.CreateDirectory(sourceRoot);
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(dataRoot, id);
            await store.SetAsync("authoritative", "committed-before-index-upgrade");
            var sourceId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(sourceId, sourceRoot);
            var indexPath = Path.Combine(dataRoot, id.Value, "index.sqlite");
            File.Delete(indexPath);
            CreateLegacyDatabase(indexPath, id, "index", 2, "old-index-entry", "resumable-index-value");

            store = await WorkspaceStore.OpenAsync(dataRoot, id);

            Assert.Equal("committed-before-index-upgrade", await store.GetAsync("authoritative"));
            Assert.Equal("resumable-index-value", await store.GetIndexEntryAsync("old-index-entry"));
            var grant = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, CancellationToken.None));
            Assert.Equal(sourceId, grant.SourceId);
            Assert.True(grant.IsEnabled);
            AssertMigratedRole(Path.Combine(dataRoot, id.Value, "workspace.sqlite"), id, "workspace");
            AssertMigratedRole(indexPath, id, "index");
        }
        finally
        {
            Directory.Delete(dataRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task DeniedCommitAfterWorkspaceUpgradeMutationsRollsBackAndNormalOpenRecovers()
    {
        var dataRoot = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(dataRoot, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            CreateLegacyDatabase(workspacePath, id, "workspace", 1, "profile", "preserve-on-rollback");

            var observed = new HashSet<string>(StringComparer.Ordinal);
            var deniedCommit = false;
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
            {
                var authorizer = new SQLitePCL.strdelegate_authorizer((_, action, first, second, _, _) =>
                {
                    if (action == SQLitePCL.raw.SQLITE_ALTER_TABLE && second == "workspace_identity")
                        observed.Add("alter-identity");
                    if (action == SQLitePCL.raw.SQLITE_UPDATE && first == "workspace_identity" && second == "kind")
                        observed.Add("assign-role");
                    if (action == SQLitePCL.raw.SQLITE_CREATE_TABLE && first == "source_grants")
                        observed.Add("create-grants");
                    if (action == SQLitePCL.raw.SQLITE_CREATE_TABLE && first == "bookmarks")
                        observed.Add("create-bookmarks");
                    if (action == SQLitePCL.raw.SQLITE_CREATE_TABLE && first == "notes")
                        observed.Add("create-notes");
                    if (action == SQLitePCL.raw.SQLITE_PRAGMA && first == "user_version" && second == "10")
                        observed.Add("set-version");
                    if (action == SQLitePCL.raw.SQLITE_TRANSACTION && first == "COMMIT" &&
                        observed.Contains("alter-identity") && observed.Contains("assign-role") &&
                        observed.Contains("create-grants") && observed.Contains("create-bookmarks") &&
                        observed.Contains("create-notes") && observed.Contains("set-version"))
                    {
                        deniedCommit = true;
                        return SQLitePCL.raw.SQLITE_DENY;
                    }
                    return SQLitePCL.raw.SQLITE_OK;
                });
                Assert.Equal(SQLitePCL.raw.SQLITE_OK,
                    SQLitePCL.raw.sqlite3_set_authorizer(connection.Handle, authorizer, null));

                Assert.Throws<WorkspaceDatabaseException>(() => WorkspaceDatabaseFiles.Initialize(
                    connection, id, WorkspaceDatabaseFiles.DatabaseKind.Workspace));
            }

            Assert.True(deniedCommit, "The only denial must occur at COMMIT after the upgrade statements.");
            Assert.Contains("alter-identity", observed);
            Assert.Contains("assign-role", observed);
            Assert.Contains("create-grants", observed);
            Assert.Contains("create-bookmarks", observed);
            Assert.Contains("create-notes", observed);
            Assert.Contains("set-version", observed);

            Assert.Equal(1, ReadVersion(workspacePath));
            Assert.Equal(new[] { "id" }, ReadColumns(workspacePath, "workspace_identity"));
            Assert.False(ObjectExists(workspacePath, "source_grants"));
            Assert.False(ObjectExists(workspacePath, "bookmarks"));
            Assert.False(ObjectExists(workspacePath, "notes"));
            Assert.Equal("preserve-on-rollback", ReadLegacyValue(workspacePath, "workspace_values", "profile"));

            var store = await WorkspaceStore.OpenAsync(dataRoot, id);

            Assert.Equal("preserve-on-rollback", await store.GetAsync("profile"));
            AssertMigratedRole(workspacePath, id, "workspace");
            Assert.True(ObjectExists(workspacePath, "source_grants"));
        }
        finally { Directory.Delete(dataRoot, recursive: true); }
    }

    private static void CreateLegacyDatabase(string path, WorkspaceId id, string role, int version,
        string valueKey, string value)
    {
        var dataTable = role == "workspace" ? "workspace_values" : "index_entries";
        using var connection = SqliteTestConnectionFactory.Open(path);
        using var command = connection.CreateCommand();
        var identity = version == 1
            ? "CREATE TABLE workspace_identity (id TEXT NOT NULL); " +
              "INSERT INTO workspace_identity(id) VALUES($id); "
            : "CREATE TABLE workspace_identity (id TEXT NOT NULL, kind TEXT NOT NULL); " +
              "INSERT INTO workspace_identity(id, kind) VALUES($id, $kind); ";
        command.CommandText = "PRAGMA foreign_keys = OFF; " + identity +
                              $"CREATE TABLE {dataTable} (key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); " +
                              $"INSERT INTO {dataTable}(key, value) VALUES($key, $value); " +
                              $"PRAGMA user_version = {version};";
        command.Parameters.AddWithValue("$id", id.Value);
        if (version == 2) command.Parameters.AddWithValue("$kind", role);
        command.Parameters.AddWithValue("$key", valueKey);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static void CreateFutureDatabase(string path, int version)
    {
        using var connection = SqliteTestConnectionFactory.Open(path);
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE TABLE future_data (value TEXT NOT NULL); PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }

    private static void AssertMigratedRole(string path, WorkspaceId id, string expectedRole)
    {
        Assert.Equal(10, ReadVersion(path));
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, kind FROM workspace_identity;";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(id.Value, reader.GetString(0));
        Assert.Equal(expectedRole, reader.GetString(1));
        Assert.False(reader.Read());
        Assert.Equal(expectedRole == "workspace", ObjectExists(path, "notes"));
    }

    private static int ReadVersion(string path)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static long ReadScalar(string path, string sql)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static string ReadStringScalar(string path, string sql)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar())!;
    }

    private static bool ObjectExists(string path, string name)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }

    private static string[] ReadColumns(string path, string table)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info('{table}');";
        using var reader = command.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(1));
        return columns.ToArray();
    }

    private static string? ReadLegacyValue(string path, string table, string key)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT value FROM {table} WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-migration-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return Path.GetFullPath(path);
    }
}
