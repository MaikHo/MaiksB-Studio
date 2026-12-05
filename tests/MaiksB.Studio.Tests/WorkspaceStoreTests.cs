using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;
using System.Diagnostics;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises the two-file workspace persistence boundary with synthetic data.</summary>
public sealed class WorkspaceStoreTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TwoWorkspacesStaySeparateAcrossReopenAndIndexRebuild()
    {
        var root = NewRoot();
        try
        {
            var firstId = WorkspaceId.Create();
            var secondId = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, firstId);
            var second = await WorkspaceStore.OpenAsync(root, secondId);
            await first.SetAsync("profile", "alpha");
            await second.SetAsync("profile", "beta");
            await first.SetIndexEntryAsync("note", "derived-alpha");

            first = await WorkspaceStore.OpenAsync(root, firstId);
            second = await WorkspaceStore.OpenAsync(root, secondId);

            Assert.Equal("alpha", await first.GetAsync("profile"));
            Assert.Equal("beta", await second.GetAsync("profile"));
            Assert.Null(await second.GetIndexEntryAsync("note"));
            await first.RebuildIndexAsync();
            Assert.Equal("alpha", await first.GetAsync("profile"));
            Assert.Null(await first.GetIndexEntryAsync("note"));
            Assert.True(File.Exists(Path.Combine(root, firstId.Value, "workspace.sqlite")));
            Assert.True(File.Exists(Path.Combine(root, firstId.Value, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspaceStateSurvivesFreshTestHostProcess()
    {
        var inheritedRoot = Environment.GetEnvironmentVariable("MAIKSB_PROCESS_STORE_ROOT");
        if (inheritedRoot is not null)
        {
            var inheritedId = WorkspaceId.Parse(Environment.GetEnvironmentVariable("MAIKSB_PROCESS_WORKSPACE_ID")!);
            var childStore = await WorkspaceStore.OpenAsync(inheritedRoot, inheritedId);
            Assert.Equal("written-by-parent-process", await childStore.GetAsync("process-restart"));
            return;
        }

        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("process-restart", "written-by-parent-process");

            var projectPath = FindTestProjectPath();
            var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add(projectPath);
            startInfo.ArgumentList.Add("--configuration");
            startInfo.ArgumentList.Add("Release");
            startInfo.ArgumentList.Add("--no-build");
            startInfo.ArgumentList.Add("--no-restore");
            startInfo.ArgumentList.Add("--filter");
            startInfo.ArgumentList.Add("FullyQualifiedName=MaiksB.Studio.Tests.WorkspaceStoreTests.WorkspaceStateSurvivesFreshTestHostProcess");
            startInfo.Environment["MAIKSB_PROCESS_STORE_ROOT"] = root;
            startInfo.Environment["MAIKSB_PROCESS_WORKSPACE_ID"] = id.Value;

            using var process = Process.Start(startInfo)!;
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            var output = await outputTask;
            var error = await errorTask;
            Assert.True(process.ExitCode == 0, $"Child test host exited {process.ExitCode}.\n{output}\n{error}");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("workspace.sqlite")]
    [InlineData("index.sqlite")]
    [Trait("Suite", "Integration")]
    public async Task NewerSchemaIsRejectedWithoutChangingDatabaseBytes(string fileName)
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, fileName);
            using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE future_data(secret TEXT); PRAGMA user_version = 42;";
                command.ExecuteNonQuery();
            }
            var before = await File.ReadAllBytesAsync(path);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("Schema 42", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SwappedDatabaseRolesAreRejectedOnOpenAndEveryAccessWithoutChangingBytes()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            await store.SetAsync("authoritative", "keep");
            await store.SetIndexEntryAsync("derived", "rebuildable");
            var directory = Path.Combine(root, id.Value);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var indexPath = Path.Combine(directory, "index.sqlite");
            var workspaceBytes = await File.ReadAllBytesAsync(workspacePath);
            var indexBytes = await File.ReadAllBytesAsync(indexPath);
            var temporaryPath = Path.Combine(directory, "swap.tmp");
            File.Move(workspacePath, temporaryPath);
            File.Move(indexPath, workspacePath);
            File.Move(temporaryPath, indexPath);

            var openError = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));
            Assert.Contains("Rolle", openError.Message);
            var accessError = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => store.GetAsync("authoritative"));
            Assert.Contains("Rolle", accessError.Message);
            Assert.Equal(indexBytes, await File.ReadAllBytesAsync(workspacePath));
            Assert.Equal(workspaceBytes, await File.ReadAllBytesAsync(indexPath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("workspace.sqlite", "index.sqlite")]
    [InlineData("index.sqlite", "workspace.sqlite")]
    [Trait("Suite", "Integration")]
    public async Task ForeignUnmarkedSqliteFileIsRejectedWithoutMutationOrCounterpartCreation(
        string existingFileName, string missingFileName)
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, existingFileName);
            using (var connection = new SqliteConnection($"Data Source={workspacePath}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE user_data(secret TEXT); INSERT INTO user_data VALUES('preserve'); PRAGMA user_version = 0;";
                command.ExecuteNonQuery();
            }
            var before = await File.ReadAllBytesAsync(workspacePath);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("eigene Tabellen", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(workspacePath));
            Assert.False(File.Exists(Path.Combine(directory, missingFileName)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MalformedExistingFileIsRejectedWithoutMutationOrCounterpartCreation()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            var bytes = "not a SQLite database"u8.ToArray();
            await File.WriteAllBytesAsync(workspacePath, bytes);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("SQLite", error.Message);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(workspacePath));
            Assert.False(File.Exists(Path.Combine(directory, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CorruptWorkspaceRoleMetadataIsRejectedWithoutMutation()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            using (var connection = new SqliteConnection($"Data Source={workspacePath}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL, kind TEXT NOT NULL); " +
                                      "CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); " +
                                      "INSERT INTO workspace_identity(id, kind) VALUES($id, 'unknown-role'); " +
                                      "PRAGMA user_version = 2;";
                command.Parameters.AddWithValue("$id", id.Value);
                command.ExecuteNonQuery();
            }
            var before = await File.ReadAllBytesAsync(workspacePath);

            var error = await Assert.ThrowsAsync<WorkspaceDatabaseException>(() => WorkspaceStore.OpenAsync(root, id));

            Assert.Contains("unknown-role", error.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(workspacePath));
            Assert.False(File.Exists(Path.Combine(directory, "index.sqlite")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RecognizedVersionOneWorkspaceMigratesWithoutLosingValues()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var directory = Path.Combine(root, id.Value);
            Directory.CreateDirectory(directory);
            var workspacePath = Path.Combine(directory, "workspace.sqlite");
            using (var connection = new SqliteConnection($"Data Source={workspacePath}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE workspace_identity(id TEXT NOT NULL); " +
                                      "CREATE TABLE workspace_values(key TEXT PRIMARY KEY NOT NULL, value TEXT NOT NULL); " +
                                      "INSERT INTO workspace_identity(id) VALUES($id); " +
                                      "INSERT INTO workspace_values(key, value) VALUES('kept', 'existing-value'); " +
                                      "PRAGMA user_version = 1;";
                command.Parameters.AddWithValue("$id", id.Value);
                command.ExecuteNonQuery();
            }

            var store = await WorkspaceStore.OpenAsync(root, id);

            Assert.Equal("existing-value", await store.GetAsync("kept"));
            using var migrated = new SqliteConnection($"Data Source={workspacePath};Mode=ReadOnly");
            migrated.Open();
            using var version = migrated.CreateCommand();
            version.CommandText = "PRAGMA user_version;";
            Assert.Equal(2L, (long)version.ExecuteScalar()!);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task TransactionFailureRollsBackEveryWrite()
    {
        var root = NewRoot();
        try
        {
            var store = await WorkspaceStore.OpenAsync(root, WorkspaceId.Create());
            await store.SetAsync("stable", "before");

            await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync(session =>
            {
                session.Set("stable", "after");
                session.Set("partial", "must rollback");
                throw new InvalidOperationException("synthetic failure");
            }));

            Assert.Equal("before", await store.GetAsync("stable"));
            Assert.Null(await store.GetAsync("partial"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task IndependentConnectionsSerializeWritesWithoutLosingValues()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, id);
            var second = await WorkspaceStore.OpenAsync(root, id);
            var writes = Enumerable.Range(0, 32).Select(i =>
                (i % 2 == 0 ? first : second).SetAsync($"key-{i}", $"value-{i}"));
            await Task.WhenAll(writes);

            for (var i = 0; i < 32; i++)
                Assert.Equal($"value-{i}", await first.GetAsync($"key-{i}"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task LockedDatabaseStopsWaitingWithinConfiguredBusyBound()
    {
        var root = NewRoot();
        try
        {
            var store = await WorkspaceStore.OpenAsync(root, WorkspaceId.Create());
            await store.SetAsync("locked", "initial");
            using var locker = new SqliteConnection($"Data Source={store.WorkspaceFilePath}");
            locker.Open();
            using var transaction = locker.BeginTransaction(deferred: false);
            using (var command = locker.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE workspace_values SET value = 'held' WHERE key = 'locked';";
                command.ExecuteNonQuery();
            }

            var timer = Stopwatch.StartNew();
            await Assert.ThrowsAsync<SqliteException>(() => store.SetAsync("blocked", "value"));
            timer.Stop();

            Assert.InRange(timer.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
            transaction.Rollback();
            Assert.Equal("initial", await store.GetAsync("locked"));
            Assert.Null(await store.GetAsync("blocked"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspaceIdentityMismatchIsRejected()
    {
        var root = NewRoot();
        try
        {
            var originalId = WorkspaceId.Create();
            var original = await WorkspaceStore.OpenAsync(root, originalId);
            var otherDirectory = Path.Combine(root, WorkspaceId.Create().Value);
            Directory.CreateDirectory(otherDirectory);
            File.Copy(original.WorkspaceFilePath, Path.Combine(otherDirectory, "workspace.sqlite"));

            await Assert.ThrowsAsync<WorkspaceDatabaseException>(() =>
                WorkspaceStore.OpenAsync(root, WorkspaceId.Parse(Path.GetFileName(otherDirectory))));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "maiksb-workspace-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string FindTestProjectPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var projectPath = Path.Combine(directory.FullName, "MaiksB.Studio.Tests.csproj");
            if (File.Exists(projectPath)) return projectPath;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Das Testprojekt wurde im Buildpfad nicht gefunden.");
    }
}
