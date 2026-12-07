using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace MaiksB.Studio.Tests;

/// <summary>Probes the bounded SQLite value-write contract with synthetic workspace files.</summary>
public sealed class WorkspaceValuesLockTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspaceValueWriteCompletesAfterObservedSqliteBusyWaitIsReleased()
    {
        var root = NewRoot();
        using var busy = new ControlledBusyHandler();
        try
        {
            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, WorkspaceId.Create(), CancellationToken.None);
            var values = new WorkspaceValuesStore(databases.Workspace);
            await values.SetAsync("existing", "before", CancellationToken.None);

            using var locker = SqliteTestConnectionFactory.Open(databases.WorkspaceFilePath);
            using var transaction = locker.BeginTransaction(deferred: false);
            HoldUncommittedValueChange(locker, transaction);

            var observedValues = new WorkspaceValuesStore(new BusyObservedWorkspaceOpener(databases.Workspace, busy));
            var waitingWrite = observedValues.SetAsync("after-wait", "persisted", CancellationToken.None);
            await ObserveWaitAndReleaseAsync(waitingWrite, transaction, busy, values, injectProbeFailure: false);

            Assert.True(waitingWrite.IsCompletedSuccessfully);
            busy.AssertNoCallbackErrors();
            busy.AssertNoActiveCallbacks();
            Assert.Equal("before", await values.GetAsync("existing", CancellationToken.None));
            Assert.Equal("persisted", await values.GetAsync("after-wait", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ProbeFailureStillReleasesCallbackAndWaitsForAdapterConnectionToClose()
    {
        var root = NewRoot();
        using var busy = new ControlledBusyHandler();
        try
        {
            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, WorkspaceId.Create(), CancellationToken.None);
            var values = new WorkspaceValuesStore(databases.Workspace);
            await values.SetAsync("existing", "before", CancellationToken.None);

            using var locker = SqliteTestConnectionFactory.Open(databases.WorkspaceFilePath);
            using var transaction = locker.BeginTransaction(deferred: false);
            HoldUncommittedValueChange(locker, transaction);

            var observedValues = new WorkspaceValuesStore(new BusyObservedWorkspaceOpener(databases.Workspace, busy));
            var waitingWrite = observedValues.SetAsync("after-wait", "persisted", CancellationToken.None);
            await Assert.ThrowsAsync<ControlledProbeFailureException>(() =>
                ObserveWaitAndReleaseAsync(waitingWrite, transaction, busy, values, injectProbeFailure: true));

            Assert.True(waitingWrite.IsCompletedSuccessfully);
            busy.AssertNoCallbackErrors();
            busy.AssertNoActiveCallbacks();
            Assert.Equal("before", await values.GetAsync("existing", CancellationToken.None));
            Assert.Equal("persisted", await values.GetAsync("after-wait", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-workspace-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void HoldUncommittedValueChange(SqliteConnection locker, SqliteTransaction transaction)
    {
        using var command = locker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE workspace_values SET value = 'uncommitted' WHERE key = 'existing';";
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static async Task ObserveWaitAndReleaseAsync(Task waitingWrite, SqliteTransaction transaction,
        ControlledBusyHandler busy, WorkspaceValuesStore values, bool injectProbeFailure)
    {
        var lockReleased = false;
        try
        {
            var callbacksBeforeRelease = await busy.WaitUntilBusyAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, callbacksBeforeRelease);
            Assert.False(waitingWrite.IsCompleted);
            Assert.Equal("before", await values.GetAsync("existing", CancellationToken.None));
            Assert.Null(await values.GetAsync("after-wait", CancellationToken.None));
            if (injectProbeFailure)
                throw new ControlledProbeFailureException();
        }
        finally
        {
            try
            {
                if (!lockReleased)
                {
                    transaction.Rollback();
                    lockReleased = true;
                }
            }
            finally
            {
                busy.Release();
                try
                {
                    // SetAsync completes only after its connection's using-scope has disposed the native handle.
                    await waitingWrite.ConfigureAwait(false);
                }
                catch (SqliteException) when (!lockReleased)
                {
                    // Preserve an earlier probe/rollback failure while still joining and closing the writer.
                }
            }
        }
    }

    private sealed class ControlledProbeFailureException : Exception { }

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
        private readonly ManualResetEventSlim _callbacksIdle = new(true);
        private readonly ConcurrentQueue<Exception> _callbackErrors = new();
        private readonly NativeBusyCallback _callback;
        private int _activeCallbacks;
        private int _retryAllowance = 1;

        public ControlledBusyHandler() => _callback = OnBusy;

        public Task<int> WaitUntilBusyAsync() => _busyObserved.Task;

        public void Attach(SqliteConnection connection)
        {
            var result = NativeMethods.sqlite3_busy_handler(connection.Handle!, _callback, IntPtr.Zero);
            if (result != 0)
                throw new InvalidOperationException($"sqlite3_busy_handler failed with code {result}.");
        }

        public void Release() => _release.Set();

        public void AssertNoCallbackErrors() => Assert.Empty(_callbackErrors);

        public void AssertNoActiveCallbacks() => Assert.Equal(0, Volatile.Read(ref _activeCallbacks));

        private int OnBusy(IntPtr _, int priorCalls)
        {
            var activeCallbacks = Interlocked.Increment(ref _activeCallbacks);
            try
            {
                if (activeCallbacks == 1)
                    _callbacksIdle.Reset();
                _busyObserved.TrySetResult(priorCalls);
                if (!_release.Wait(TimeSpan.FromSeconds(10)))
                    return 0;
                return Interlocked.Exchange(ref _retryAllowance, 0) == 1 ? 1 : 0;
            }
            catch (Exception error)
            {
                // Never let a managed exception cross the unmanaged SQLite callback boundary.
                _callbackErrors.Enqueue(error);
                return 0;
            }
            finally
            {
                try
                {
                    if (Interlocked.Decrement(ref _activeCallbacks) == 0)
                        _callbacksIdle.Set();
                }
                catch (Exception error)
                {
                    _callbackErrors.Enqueue(error);
                }
            }
        }

        public void Dispose()
        {
            Release();
            if (!_callbacksIdle.Wait(TimeSpan.FromSeconds(5)))
                throw new InvalidOperationException("SQLite busy callback remained active during fixture disposal.");
            _callbacksIdle.Dispose();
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
