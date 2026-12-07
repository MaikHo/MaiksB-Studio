using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;
using System.Runtime.InteropServices;

namespace MaiksB.Studio.Tests;

/// <summary>Probes the bounded SQLite value-write contract with synthetic workspace files.</summary>
public sealed class WorkspaceValuesLockTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspaceValueWriteCompletesAfterObservedSqliteBusyWaitIsReleased()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-workspace-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var busy = new ControlledBusyHandler();
        try
        {
            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, WorkspaceId.Create(), CancellationToken.None);
            var values = new WorkspaceValuesStore(databases.Workspace);
            await values.SetAsync("existing", "before", CancellationToken.None);

            using var locker = SqliteTestConnectionFactory.Open(databases.WorkspaceFilePath);
            using var transaction = locker.BeginTransaction(deferred: false);
            using (var command = locker.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE workspace_values SET value = 'uncommitted' WHERE key = 'existing';";
                Assert.Equal(1, command.ExecuteNonQuery());
            }

            var observedValues = new WorkspaceValuesStore(new BusyObservedWorkspaceOpener(databases.Workspace, busy));
            Task? waitingWrite = null;
            var lockReleased = false;
            try
            {
                waitingWrite = observedValues.SetAsync("after-wait", "persisted", CancellationToken.None);
                var callbacksBeforeRelease = await busy.WaitUntilBusyAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(0, callbacksBeforeRelease);
                Assert.False(waitingWrite.IsCompleted);
                Assert.Equal("before", await values.GetAsync("existing", CancellationToken.None));
                Assert.Null(await values.GetAsync("after-wait", CancellationToken.None));

                transaction.Rollback();
                lockReleased = true;
                busy.Release();
                await waitingWrite.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                if (!lockReleased)
                {
                    transaction.Rollback();
                    busy.Release();
                    if (waitingWrite is not null)
                    {
                        try { await waitingWrite.WaitAsync(TimeSpan.FromSeconds(5)); }
                        catch (SqliteException) { }
                    }
                }
            }

            Assert.Equal("before", await values.GetAsync("existing", CancellationToken.None));
            Assert.Equal("persisted", await values.GetAsync("after-wait", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class BusyObservedWorkspaceOpener(
        IWorkspaceDatabaseOpener inner,
        ControlledBusyHandler handler) : IWorkspaceDatabaseOpener
    {
        public SqliteConnection Open()
        {
            var connection = inner.Open();
            try
            {
                handler.Attach(connection);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }

    private sealed class ControlledBusyHandler : IDisposable
    {
        private readonly TaskCompletionSource<int> _busyObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly NativeBusyCallback _callback;

        public ControlledBusyHandler() => _callback = OnBusy;

        public Task<int> WaitUntilBusyAsync() => _busyObserved.Task;

        public void Attach(SqliteConnection connection)
        {
            var result = NativeMethods.sqlite3_busy_handler(connection.Handle!, _callback, IntPtr.Zero);
            if (result != 0)
                throw new InvalidOperationException($"sqlite3_busy_handler failed with code {result}.");
        }

        public void Release() => _release.Set();

        private int OnBusy(IntPtr _, int priorCalls)
        {
            _busyObserved.TrySetResult(priorCalls);
            return _release.Wait(TimeSpan.FromSeconds(10)) ? 1 : 0;
        }

        public void Dispose()
        {
            _release.Set();
            _release.Dispose();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NativeBusyCallback(IntPtr context, int priorCalls);

    private static class NativeMethods
    {
        [DllImport("e_sqlite3", EntryPoint = "sqlite3_busy_handler", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_busy_handler(
            SQLitePCL.sqlite3 database,
            NativeBusyCallback callback,
            IntPtr context);
    }
}
