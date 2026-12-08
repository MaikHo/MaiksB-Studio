using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceDatabaseBusyPhaseTests
{
    [Fact]
    public async Task ExclusiveLockBlocksVerifiedSchemaReadAfterConnectionConfiguration()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-issue104", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, id, CancellationToken.None);
            var values = new WorkspaceValuesStore(databases.Workspace);
            await values.SetAsync("sentinel", "before", CancellationToken.None);

            using var locker = SqliteTestConnectionFactory.Open(databases.WorkspaceFilePath);
            using (var begin = locker.CreateCommand())
            {
                begin.CommandText = "BEGIN EXCLUSIVE;";
                begin.ExecuteNonQuery();
            }

            try
            {
                using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = databases.WorkspaceFilePath,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false,
                    DefaultTimeout = 2
                }.ToString()))
                {
                    connection.Open();
                    using var setup = connection.CreateCommand();
                    setup.CommandText = "PRAGMA busy_timeout = 2000; PRAGMA foreign_keys = ON;";
                    setup.ExecuteNonQuery();

                    using var schemaVersion = connection.CreateCommand();
                    schemaVersion.CommandText = "PRAGMA user_version;";
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var error = Assert.Throws<SqliteException>(() => schemaVersion.ExecuteScalar());
                    timer.Stop();
                    Assert.Equal(5, error.SqliteErrorCode);
                    Assert.Equal(5, error.SqliteExtendedErrorCode);
                    Assert.InRange(timer.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
                }

                var openError = Assert.Throws<WorkspaceDatabaseException>(() =>
                {
                    using var unexpected = databases.Workspace.Open();
                });
                var sqliteError = Assert.IsType<SqliteException>(openError.InnerException);
                Assert.Equal(5, sqliteError.SqliteErrorCode);
                Assert.Equal(5, sqliteError.SqliteExtendedErrorCode);
            }
            finally
            {
                using var rollback = locker.CreateCommand();
                rollback.CommandText = "ROLLBACK;";
                rollback.ExecuteNonQuery();
            }

            Assert.Equal("before", await values.GetAsync("sentinel", CancellationToken.None));
            using var verified = databases.Workspace.Open();
            using var versionCheck = verified.CreateCommand();
            versionCheck.CommandText = "SELECT sqlite_version();";
            Assert.Equal("3.53.3", versionCheck.ExecuteScalar());
            using var identityCheck = verified.CreateCommand();
            identityCheck.CommandText = "SELECT id, kind FROM workspace_identity;";
            using var reader = identityCheck.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(id.Value, reader.GetString(0));
            Assert.Equal("workspace", reader.GetString(1));
            Assert.False(reader.Read());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
