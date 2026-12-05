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
}
