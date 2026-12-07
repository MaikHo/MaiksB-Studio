using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

/// <summary>Verifies the on-disk contract for supported per-file schema upgrades.</summary>
public sealed class WorkspaceMigrationTests
{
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
    public async Task VersionThreeReferencePairRetainsRolesAuthorityGrantAndIndexAcrossReopen()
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
    public async Task MixedVersionPairResumesWhenWorkspaceRoleAlreadyReachedVersionThree()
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
        Assert.Equal(3, ReadVersion(path));
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, kind FROM workspace_identity;";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(id.Value, reader.GetString(0));
        Assert.Equal(expectedRole, reader.GetString(1));
        Assert.False(reader.Read());
    }

    private static int ReadVersion(string path)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static bool ObjectExists(string path, string name)
    {
        using var connection = SqliteTestConnectionFactory.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-migration-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return Path.GetFullPath(path);
    }
}
