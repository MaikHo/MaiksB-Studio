using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

public sealed class DesktopShutdownCoordinatorTests
{
    [Fact]
    [Trait("Suite", "Unit")]
    public async Task RepeatedCloseRequestsShareOneDrainAndDisposeOwnedResourcesOnce()
    {
        var dispatcher = new InlineUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = operations.RunAsync(async (_, _) =>
        {
            entered.TrySetResult();
            await releaseOperation.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        var resources = new ControlledResources();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher, TimeSpan.FromSeconds(8));
        var firstClose = coordinator.RequestShutdownAsync();
        await resources.StopStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        var repeatedClose = coordinator.RequestShutdownAsync();

        Assert.Same(firstClose, repeatedClose);
        Assert.False(firstClose.IsCompleted);
        Assert.True(resources.StopCalls == 1);

        releaseOperation.TrySetResult();
        resources.ReleaseStop.TrySetResult();
        Assert.Equal(DesktopShutdownResult.ReadyToExit, await firstClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, resources.DisposeAsyncCalls);
        Assert.True(resources.IsDisposed);
        Assert.Equal(DesktopShutdownResult.ReadyToExit, await coordinator.RequestShutdownAsync());
        Assert.Equal(1, resources.DisposeAsyncCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task TimeoutKeepsRunningOperationOwnerAndUiRecoverableAndRejectsLateCommit()
    {
        var dispatcher = new InlineUiDispatcher();
        var time = new ManualTimeProvider();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var session = operations.CurrentSession!;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = 0;
        var operation = operations.RunAsync(async (token, capturedSession) =>
        {
            entered.TrySetResult();
            await releaseOperation.Task;
            if (operations.CanApply(capturedSession, token)) applied++;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        var resources = new ControlledResources();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher,
            TimeSpan.FromSeconds(10), time);
        var shutdown = coordinator.RequestShutdownAsync();
        await resources.StopStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        resources.ReleaseStop.TrySetResult();
        time.Advance(TimeSpan.FromSeconds(11));

        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await shutdown.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(operations.IsActive);
        Assert.True(resources.ActivateCalls >= 1);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        Assert.False(session.IsActive);

        releaseOperation.TrySetResult();
        await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, applied);
        Assert.True(session.IsDisposed);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task RetryWaitsForPreviouslyDeactivatedOperationGeneration()
    {
        var dispatcher = new InlineUiDispatcher();
        var time = new ManualTimeProvider();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = operations.RunAsync(async (_, _) =>
        {
            entered.TrySetResult();
            await releaseOperation.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        // This generation is already inactive when shutdown begins, but still owns live work.
        operations.Deactivate();
        operations.Activate();
        var resources = new ControlledResources();
        resources.ReleaseStop.TrySetResult();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher,
            TimeSpan.FromSeconds(10), time);

        var firstClose = coordinator.RequestShutdownAsync();
        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await firstClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, resources.DisposeAsyncCalls);

        var secondClose = coordinator.RequestShutdownAsync();
        Assert.False(secondClose.IsCompleted);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await secondClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, resources.DisposeAsyncCalls);

        releaseOperation.TrySetResult();
        await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(DesktopShutdownResult.ReadyToExit,
            await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, resources.DisposeAsyncCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task SecondCloseWaitsForOperationFromTimedOutShutdown()
    {
        var dispatcher = new InlineUiDispatcher();
        var time = new ManualTimeProvider();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = operations.RunAsync(async (_, _) =>
        {
            entered.TrySetResult();
            await releaseOperation.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        var resources = new ControlledResources();
        resources.ReleaseStop.TrySetResult();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher,
            TimeSpan.FromSeconds(10), time);
        var firstClose = coordinator.RequestShutdownAsync();
        await resources.StopStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(11));

        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await firstClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, resources.DisposeAsyncCalls);

        var secondClose = coordinator.RequestShutdownAsync();
        Assert.False(secondClose.IsCompleted);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await secondClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(0, resources.DisposeAsyncCalls);

        releaseOperation.TrySetResult();
        await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(DesktopShutdownResult.ReadyToExit,
            await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, resources.DisposeAsyncCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task PendingTerminalDisposalRemainsTrackedAcrossBoundedRetries()
    {
        var dispatcher = new InlineUiDispatcher();
        var time = new ManualTimeProvider();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var resources = new ControlledResources { HoldDispose = true };
        resources.ReleaseStop.TrySetResult();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher,
            TimeSpan.FromSeconds(10), time);

        var firstClose = coordinator.RequestShutdownAsync();
        await resources.DisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(firstClose.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await firstClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, resources.DisposeAsyncCalls);

        var secondClose = coordinator.RequestShutdownAsync();
        Assert.False(secondClose.IsCompleted);
        Assert.Equal(1, resources.DisposeAsyncCalls);
        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await secondClose.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));

        resources.ReleaseDispose.TrySetResult();
        Assert.Equal(DesktopShutdownResult.ReadyToExit,
            await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, resources.DisposeAsyncCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task StopFailureDoesNotSkipOperationDrainOrDisposeLiveOwner()
    {
        var dispatcher = new InlineUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = operations.RunAsync(async (_, _) =>
        {
            entered.TrySetResult();
            await releaseOperation.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        var resources = new ControlledResources { StopFailure = new InvalidOperationException("synthetic stop failure") };
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher, TimeSpan.FromSeconds(3));

        var shutdown = coordinator.RequestShutdownAsync();
        await resources.StopStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(shutdown.IsCompleted);
        releaseOperation.TrySetResult();
        Assert.Equal(DesktopShutdownResult.Failed, await shutdown.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(operations.IsActive);
        Assert.Equal(1, resources.StopCalls);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        Assert.False(resources.IsDisposed);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task BusyObserverFailureStillCancelsAndDrainsBeforeCloseIsRefused()
    {
        var dispatcher = new InlineUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        var operation = operations.RunAsync(async (operationToken, _) =>
        {
            token = operationToken;
            entered.TrySetResult();
            await releaseOperation.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        operations.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceOperationLifecycle.IsBusy) && !operations.IsBusy)
                throw new InvalidOperationException("synthetic shutdown observer failure");
        };

        var resources = new ControlledResources();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher, TimeSpan.FromSeconds(3));
        var shutdown = coordinator.RequestShutdownAsync();
        await resources.StopStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(token.IsCancellationRequested);
        Assert.False(shutdown.IsCompleted);
        releaseOperation.TrySetResult();
        resources.ReleaseStop.TrySetResult();

        Assert.Equal(DesktopShutdownResult.Failed, await shutdown.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        Assert.True(operations.IsActive);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task TerminalDisposeTimeoutExceptionFaultIsNotBudgetTimeoutOrRepeated()
    {
        var dispatcher = new InlineUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var resources = new ControlledResources { DisposeFailure = new TimeoutException("synthetic adapter timeout fault") };
        resources.ReleaseStop.TrySetResult();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher, TimeSpan.FromSeconds(3));

        Assert.Equal(DesktopShutdownResult.Failed,
            await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(DesktopShutdownResult.Failed,
            await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(operations.IsActive);
        Assert.Equal(1, resources.DisposeAsyncCalls);
        Assert.Equal(0, resources.ActivateCalls);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task FaultedDrainWithTimeoutExceptionIsFailureNotBudgetTimeout()
    {
        var dispatcher = new InlineUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var resources = new ControlledResources
        {
            StopFailure = new TimeoutException("synthetic watcher fault, already completed")
        };
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher, TimeSpan.FromSeconds(3));

        Assert.Equal(DesktopShutdownResult.Failed,
            await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(operations.IsActive);
        Assert.Equal(1, resources.StopCalls);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        Assert.True(resources.ActivateCalls > 0);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task ShutdownWaitsForNativePickerTaskAndItsFaultObservation()
    {
        var dispatcher = new InlineUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        operations.Activate();
        var session = operations.CurrentSession!;
        var nativeSelection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pickerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker = new FolderPickerOperation(nativeSelection.Task);
        var oldPickerOperation = operations.RunAsync(async (token, capturedSession) =>
        {
            await operations.PickFolderAsync(() =>
            {
                pickerStarted.TrySetResult();
                return Task.FromResult(picker);
            }, token, capturedSession.Token);
        }, CancellationToken.None, (_, _, _) => { });
        await pickerStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        var resources = new ControlledResources();
        var coordinator = new DesktopShutdownCoordinator(operations, () => resources, dispatcher, TimeSpan.FromSeconds(5));
        var shutdown = coordinator.RequestShutdownAsync();
        await oldPickerOperation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        await resources.StopStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        resources.ReleaseStop.TrySetResult();

        Assert.False(shutdown.IsCompleted);
        Assert.Equal(0, resources.DisposeAsyncCalls);
        nativeSelection.TrySetException(new IOException("synthetic late native-picker failure"));

        Assert.Equal(DesktopShutdownResult.ReadyToExit, await shutdown.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
        await picker.LateCompletionObserved.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, resources.DisposeAsyncCalls);
        Assert.True(session.IsDisposed);
    }

    private sealed class InlineUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class ControlledResources : IWorkspaceResources
    {
        public TaskCompletionSource StopStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseStop { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DisposeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseDispose { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int StopCalls { get; private set; }
        public int DisposeAsyncCalls { get; private set; }
        public int ActivateCalls { get; private set; }
        public Exception? StopFailure { get; init; }
        public Exception? DisposeFailure { get; init; }
        public bool HoldDispose { get; init; }
        public string SessionId { get; } = Guid.NewGuid().ToString("N");
        public IWorkspaceSession Session => throw new NotSupportedException("No workspace operations are used by this lifecycle fixture.");
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed { get; private set; }

        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => false;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync()
        {
            StopCalls++;
            StopStarted.TrySetResult();
            return StopFailure is { } failure
                ? ValueTask.FromException(failure)
                : new ValueTask(ReleaseStop.Task);
        }

        public void Activate() => ActivateCalls++;
        public void Dispose() => _ = DisposeAsync();
        public ValueTask DisposeAsync()
        {
            DisposeAsyncCalls++;
            IsDisposed = true;
            DisposeStarted.TrySetResult();
            if (DisposeFailure is { } failure) return ValueTask.FromException(failure);
            if (HoldDispose) return new ValueTask(ReleaseDispose.Task);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        private readonly List<ManualTimer> _timers = [];

        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now.UtcTicks;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan amount)
        {
            _now += amount;
            foreach (var timer in _timers.ToArray()) timer.FireIfDue(_now);
        }

        private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state,
            TimeSpan dueTime, TimeSpan period) : ITimer
        {
            private DateTimeOffset? _dueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
            private bool _disposed;

            public bool Change(TimeSpan newDueTime, TimeSpan newPeriod)
            {
                if (_disposed) return false;
                _dueAt = newDueTime == Timeout.InfiniteTimeSpan ? null : owner._now + newDueTime;
                return true;
            }

            public void Dispose() => _disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }

            public void FireIfDue(DateTimeOffset now)
            {
                if (_disposed || _dueAt is not { } dueAt || now < dueAt) return;
                _dueAt = period == Timeout.InfiniteTimeSpan ? null : now + period;
                callback(state);
            }
        }
    }
}
