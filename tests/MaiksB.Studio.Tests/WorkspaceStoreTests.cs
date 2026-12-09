using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using Microsoft.Data.Sqlite;
using System.Diagnostics;

namespace MaiksB.Studio.Tests;

/// <summary>Exercises the two-file workspace persistence boundary with synthetic data.</summary>
public sealed class WorkspaceStoreTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task OpenSearchHitUsesRealSqliteRevisionAndExistingReconciliationForChangedContent()
    {
        var workspaceRoot = NewRoot();
        var sourceRoot = NewRoot();
        try
        {
            const string originalContent = "revision-bound SQLite needle original";
            const string changedContent = "revision-bound SQLite needle changed";
            var nestedRoot = Path.Combine(sourceRoot, "nested");
            Directory.CreateDirectory(nestedRoot);
            var sourceFile = Path.Combine(nestedRoot, "note.md");
            await File.WriteAllTextAsync(sourceFile, originalContent);
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, id);
            var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, IsEnabled: true);
            await store.GrantSourceAsync(grant.SourceId, grant.Root);
            var scanner = new MarkdownSourceScanner();
            await store.IndexCompleteSourceAsync(grant.SourceId, await scanner.ScanAsync(grant.Root));

            var hit = Assert.Single(await store.SearchAsync(id.Value, "revision bound SQLite needle", 10,
                [grant.SourceId], CancellationToken.None));
            Assert.Equal(Path.Combine("nested", "note.md"), hit.RelativePath);
            Assert.Equal(DocumentRevision.Compute(originalContent), hit.Revision);
            var opened = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
            Assert.Equal(originalContent, opened.Document?.Content);
            Assert.Equal("nested/note.md", opened.OpenedDocumentIdentity?.RelativePath);

            await File.WriteAllTextAsync(sourceFile, changedContent);
            var stale = await new OpenSearchHit(scanner).ExecuteAsync(store, id.Value, hit, [grant]);
            Assert.Equal(OpenSearchHitDisposition.Stale, stale.Disposition);
            Assert.Null(stale.Document);
            Assert.Null(stale.Scan);
            Assert.Single(await store.SearchAsync(id.Value, "original", 10, [grant.SourceId], CancellationToken.None));

            var reconciled = await new ReconcileSource(scanner).ExecuteAsync(store, id.Value, grant);
            Assert.Equal(SourceReconciliationDisposition.Indexed, reconciled.Disposition);
            var refreshedHit = Assert.Single(await store.SearchAsync(id.Value, "changed", 10,
                [grant.SourceId], CancellationToken.None));
            Assert.Equal(DocumentRevision.Compute(changedContent), refreshedHit.Revision);
            Assert.Empty(await store.SearchAsync(id.Value, "original", 10, [grant.SourceId], CancellationToken.None));
        }
        finally
        {
            Directory.Delete(workspaceRoot, recursive: true);
            Directory.Delete(sourceRoot, recursive: true);
        }
    }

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
    public async Task ActiveGrantReadUsesOnlyEnabledRowsWhileGrantHistoryRetainsDisabledRows()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var disabledId = Guid.NewGuid().ToString("N");
            var activeId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(disabledId, Path.Combine(root, "revoked"));
            await store.DisableSourceAsync(disabledId);
            await store.GrantSourceAsync(activeId, Path.Combine(root, "active"));

            var enabled = await store.ReadEnabledGrantsForTestAsync();
            var allGrants = await ((ISourceGrantStore)store).GetSourceGrantsAsync(id.Value, CancellationToken.None);

            Assert.Equal(activeId, Assert.Single(enabled).SourceId);
            Assert.Equal(new[] { disabledId, activeId }.Order(StringComparer.Ordinal),
                allGrants.Select(grant => grant.SourceId));
            Assert.False(Assert.Single(allGrants, grant => grant.SourceId == disabledId).IsEnabled);
            Assert.True(Assert.Single(allGrants, grant => grant.SourceId == activeId).IsEnabled);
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
            using (var connection = SqliteTestConnectionFactory.Open(path))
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
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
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
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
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
            using (var connection = SqliteTestConnectionFactory.Open(workspacePath))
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
            using var migrated = SqliteTestConnectionFactory.Open(workspacePath, SqliteOpenMode.ReadOnly);
            using var version = migrated.CreateCommand();
            version.CommandText = "PRAGMA user_version;";
            Assert.Equal(3L, (long)version.ExecuteScalar()!);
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
    public async Task IndependentConnectionsPreserveEverySuccessfulWriteUnderConcurrentLoad()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root, id);
            var second = await WorkspaceStore.OpenAsync(root, id);
            var writes = Enumerable.Range(0, 32).Select(async i =>
            {
                try
                {
                    await (i % 2 == 0 ? first : second).SetAsync($"key-{i}", $"value-{i}");
                    return (Index: i, Busy: false);
                }
                catch (Exception error) when (TestSqliteBusyClassification.IsConfirmedBusy(error))
                {
                    return (Index: i, Busy: true);
                }
            });
            var outcomes = await Task.WhenAll(writes);
            Assert.Equal(32, outcomes.Length);
            Assert.Contains(outcomes, outcome => !outcome.Busy);

            foreach (var outcome in outcomes)
            {
                var expected = outcome.Busy ? null : $"value-{outcome.Index}";
                Assert.Equal(expected, await first.GetAsync($"key-{outcome.Index}"));
            }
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
            using var locker = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath);
            using var transaction = locker.BeginTransaction(deferred: false);
            using (var command = locker.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE workspace_values SET value = 'held' WHERE key = 'locked';";
                command.ExecuteNonQuery();
            }

            using (var version = locker.CreateCommand())
            {
                version.CommandText = "SELECT sqlite_version();";
                Assert.Equal("3.53.3", version.ExecuteScalar());
            }

            var timer = Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<SqliteException>(() => store.SetAsync("blocked", "value"));
            timer.Stop();

            Assert.Equal(5, error.SqliteErrorCode);
            Assert.Equal(5, error.SqliteExtendedErrorCode);
            Assert.InRange(timer.Elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
            Assert.Equal("initial", await store.GetAsync("locked"));
            Assert.Null(await store.GetAsync("blocked"));
            transaction.Rollback();

            await store.SetAsync("blocked", "after-release");
            var reopened = await WorkspaceStore.OpenAsync(root, WorkspaceId.Parse(store.Id));
            Assert.Equal("initial", await reopened.GetAsync("locked"));
            Assert.Equal("after-release", await reopened.GetAsync("blocked"));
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
        var fullPath = Path.GetFullPath(path);
        var current = Path.GetPathRoot(fullPath)!;
        foreach (var component in Path.GetRelativePath(current, fullPath)
                     .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(current, component);
            var entry = new DirectoryInfo(candidate);
            current = entry.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? candidate;
        }
        return current;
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
