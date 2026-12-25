using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class SourceAccessModeTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ChangesAreVersionBoundAndRevocationAndRegrantAreReadOnly()
    {
        using var fixture = new TestDirectory();
        var data = Path.Combine(fixture.Path, "workspace");
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var file = Path.Combine(root, "safe.md");
        File.WriteAllText(file, "# Rohtext");
        var id = WorkspaceId.Create();
        var store = await WorkspaceStore.OpenAsync(data, id);
        var sourceId = Guid.NewGuid().ToString("N");
        await store.GrantSourceAsync(sourceId, root);
        var grants = (ISourceGrantStore)store;
        var modes = (ISourceAccessModeStore)store;
        var initial = Assert.Single(await grants.GetSourceGrantsAsync(id.Value, default));
        Assert.Equal(SourceAccessMode.ReadOnly, initial.AccessMode);
        Assert.False(initial.PermitsExplicitWrite);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            modes.ChangeAccessModeAsync(WorkspaceId.Create().Value, initial, SourceAccessMode.ReadWrite, default));
        Assert.Equal(SourceAccessModeChangeStatus.StaleOrUnavailable,
            (await modes.ChangeAccessModeAsync(id.Value, initial, (SourceAccessMode)17, default)).Status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            modes.ChangeAccessModeAsync(id.Value, initial, SourceAccessMode.ReadWrite, new CancellationToken(true)));
        Assert.Equal(initial, Assert.Single(await grants.GetSourceGrantsAsync(id.Value, default)));

        var changed = await modes.ChangeAccessModeAsync(id.Value, initial, SourceAccessMode.ReadWrite, default);
        Assert.Equal(SourceAccessModeChangeStatus.Changed, changed.Status);
        var writable = Assert.IsType<SourceGrant>(changed.Grant);
        Assert.True(writable.PermitsExplicitWrite);
        Assert.Equal(initial.Generation + 1, writable.Generation);
        Assert.False(initial.SameVersion(writable));
        Assert.Equal(SourceAccessModeChangeStatus.StaleOrUnavailable,
            (await modes.ChangeAccessModeAsync(id.Value, initial, SourceAccessMode.ReadOnly, default)).Status);
        Assert.Equal(SourceAccessModeChangeStatus.Unchanged,
            (await modes.ChangeAccessModeAsync(id.Value, writable, SourceAccessMode.ReadWrite, default)).Status);
        store = await WorkspaceStore.OpenAsync(data, id);
        Assert.Equal(writable, Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default)));
        modes = store;
        changed = await modes.ChangeAccessModeAsync(id.Value, writable, SourceAccessMode.ReadOnly, default);
        var downgraded = Assert.IsType<SourceGrant>(changed.Grant);
        Assert.False(downgraded.PermitsExplicitWrite);
        Assert.Equal(writable.Generation + 1, downgraded.Generation);
        changed = await modes.ChangeAccessModeAsync(id.Value, downgraded, SourceAccessMode.ReadWrite, default);
        await store.DisableGrantAsync(Assert.IsType<SourceGrant>(changed.Grant), default);
        var disabled = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default));
        Assert.False(disabled.IsEnabled);
        Assert.Equal(SourceAccessMode.ReadOnly, disabled.AccessMode);
        Assert.Equal(SourceAccessModeChangeStatus.StaleOrUnavailable,
            (await modes.ChangeAccessModeAsync(id.Value, disabled, SourceAccessMode.ReadWrite, default)).Status);
        var regranted = await store.TryGrantAsync(id.Value, disabled, sourceId, root, SourceFormats.Markdown, default);
        Assert.Equal(SourceAccessMode.ReadOnly, Assert.IsType<SourceGrant>(regranted).AccessMode);
        Assert.Equal("# Rohtext", File.ReadAllText(file));
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task VersionNineMigrationPreservesGrantGenerationAndDefaultsToReadOnly()
    {
        using var fixture = new TestDirectory();
        var data = Path.Combine(fixture.Path, "workspace");
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var id = WorkspaceId.Create();
        var store = await WorkspaceStore.OpenAsync(data, id);
        await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        await store.SetAsync("profile", "retained");
        var expected = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default));
        await store.DisableGrantAsync(expected, default);
        var disabled = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default));
        expected = Assert.IsType<SourceGrant>(await store.TryGrantAsync(id.Value, disabled, disabled.SourceId,
            root, SourceFormats.MarkdownAndText, default));
        using (var db = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "ALTER TABLE source_grants DROP COLUMN access_mode; PRAGMA user_version=9;";
            cmd.ExecuteNonQuery();
            Assert.Throws<OperationCanceledException>(() => WorkspaceDatabaseFiles.Initialize(db, id,
                WorkspaceDatabaseFiles.DatabaseKind.Workspace, new CancellationToken(true)));
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(9L, cmd.ExecuteScalar());
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('source_grants') WHERE name='access_mode';";
            Assert.Equal(0L, cmd.ExecuteScalar());
        }
        store = await WorkspaceStore.OpenAsync(data, id);
        Assert.Equal("retained", await store.GetAsync("profile"));
        Assert.Equal(expected, Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default)));
        Assert.False(expected.PermitsExplicitWrite);
        using var migrated = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath, SqliteOpenMode.ReadOnly);
        using var read = migrated.CreateCommand();
        read.CommandText = "PRAGMA user_version;";
        Assert.Equal(10L, read.ExecuteScalar());
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotRestoreDoesNotActivateFormerWritePermission()
    {
        using var fixture = new TestDirectory();
        var data = Path.Combine(fixture.Path, "workspace");
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var id = WorkspaceId.Create();
        var store = await WorkspaceStore.OpenAsync(data, id);
        await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var initial = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default));
        var changed = await ((ISourceAccessModeStore)store).ChangeAccessModeAsync(id.Value, initial,
            SourceAccessMode.ReadWrite, default);
        var writable = Assert.IsType<SourceGrant>(changed.Grant);
        var snapshot = Path.Combine(fixture.Path, "snapshot.sqlite");
        Assert.Equal(WorkspaceSnapshotStatus.Created,
            (await new CreateWorkspaceSnapshot().ExecuteAsync(id, store, snapshot)).Status);
        var original = File.ReadAllBytes(snapshot);
        var target = Path.Combine(fixture.Path, "restored");
        var result = await new RestoreWorkspaceSnapshot().ExecuteAsync(new WorkspaceSnapshotRestorer(), snapshot, target);
        Assert.Equal(WorkspaceRestoreStatus.Restored, result.Status);
        var restoredId = Assert.IsType<WorkspaceId>(result.WorkspaceId);
        var restored = (WorkspaceStore)await new WorkspaceStoreFactory().OpenAsync(target, restoredId, default);
        var grant = Assert.Single(await ((ISourceGrantStore)restored).GetSourceGrantsAsync(restoredId.Value, default));
        Assert.False(grant.IsEnabled);
        Assert.Equal(SourceAccessMode.ReadOnly, grant.AccessMode);
        Assert.Equal(writable, Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default)));
        Assert.Equal(original, File.ReadAllBytes(snapshot));
    }
    [Theory]
    [InlineData(SourceAccessMode.ReadOnly)]
    [InlineData(SourceAccessMode.ReadWrite)]
    [Trait("Suite", "Integration")]
    public async Task AmbiguousStoredSourceCannotConfirmOrChangeAccess(SourceAccessMode requested)
    {
        using var fixture = new TestDirectory();
        var data = Path.Combine(fixture.Path, "workspace");
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var id = WorkspaceId.Create();
        var store = await WorkspaceStore.OpenAsync(data, id);
        await store.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var expected = Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, default));
        // Simulate damaged metadata with the known column shape but without the unique-ID constraint.
        using (var db = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
        using (var command = db.CreateCommand())
        {
            command.CommandText = """
                ALTER TABLE source_grants RENAME TO malformed_backup;
                CREATE TABLE source_grants(source_id TEXT,root TEXT,enabled INTEGER,formats INTEGER,generation INTEGER,access_mode INTEGER);
                INSERT INTO source_grants SELECT source_id,root,enabled,formats,generation,access_mode FROM malformed_backup;
                INSERT INTO source_grants SELECT source_id,root,0,formats,generation,0 FROM malformed_backup;
                DROP TABLE malformed_backup;
                """;
            command.ExecuteNonQuery();
        }
        await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
            ((ISourceAccessModeStore)store).ChangeAccessModeAsync(id.Value, expected, requested, default));
        using var verify = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath, SqliteOpenMode.ReadOnly);
        using var read = verify.CreateCommand();
        read.CommandText = "SELECT COUNT(*) FROM source_grants WHERE access_mode=0 AND generation=$generation;";
        read.Parameters.AddWithValue("$generation", expected.Generation);
        Assert.Equal(2L, read.ExecuteScalar());
    }

    private sealed class TestDirectory : IDisposable
    {
        public string Path { get; }
        public TestDirectory()
        {
            var createdPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(createdPath);
            var fullPath = System.IO.Path.GetFullPath(createdPath);
            var current = System.IO.Path.GetPathRoot(fullPath)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, fullPath)
                         .Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    current = target.FullName;
            }
            Path = current;
        }
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
    }
}
