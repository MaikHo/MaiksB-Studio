using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceOperationLifecycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Suite", "Unit")]
    public async Task DeactivationCancelsRunningOperationWhenBusyObserverThrows(bool throwBeforeChange)
    {
        var lifecycle = new WorkspaceOperationLifecycle(new InlineUiDispatcher());
        lifecycle.Activate();
        var session = lifecycle.CurrentSession!;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operationToken = CancellationToken.None;
        var operation = lifecycle.RunAsync(async (token, _) =>
        {
            operationToken = token;
            entered.TrySetResult();
            await release.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        if (throwBeforeChange)
        {
            lifecycle.PropertyChanging += (_, args) =>
            {
                if (args.PropertyName == nameof(WorkspaceOperationLifecycle.IsBusy) && lifecycle.IsBusy)
                    throw new InvalidOperationException("synthetic PropertyChanging observer failure");
            };
        }
        else
        {
            lifecycle.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(WorkspaceOperationLifecycle.IsBusy) && !lifecycle.IsBusy)
                    throw new InvalidOperationException("synthetic PropertyChanged observer failure");
            };
        }

        try
        {
            var deactivationError = Record.Exception(lifecycle.Deactivate);

            Assert.IsType<InvalidOperationException>(deactivationError);
            Assert.True(operationToken.IsCancellationRequested);
        }
        finally
        {
            release.TrySetResult();
            await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.False(lifecycle.IsActive);
        Assert.True(session.IsDisposed);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task BusyPropertyChangingCannotActivateANewSessionDuringOldCleanup()
    {
        var lifecycle = new WorkspaceOperationLifecycle(new InlineUiDispatcher());
        lifecycle.Activate();
        var session = lifecycle.CurrentSession!;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operationToken = CancellationToken.None;
        var operation = lifecycle.RunAsync(async (token, _) =>
        {
            operationToken = token;
            entered.TrySetResult();
            await release.Task;
        }, CancellationToken.None, (_, _, _) => { });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        lifecycle.PropertyChanging += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceOperationLifecycle.IsBusy)) lifecycle.Activate();
        };

        try
        {
            Assert.IsType<InvalidOperationException>(Record.Exception(lifecycle.Deactivate));
            Assert.True(operationToken.IsCancellationRequested);
            Assert.False(lifecycle.IsActive);
        }
        finally
        {
            release.TrySetResult();
            await operation.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.True(session.IsDisposed);
        lifecycle.Activate();
        Assert.True(lifecycle.IsActive);
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task PickerSlotSurvivesDeactivationUntilLateFaultIsObserved()
    {
        var lifecycle = new WorkspaceOperationLifecycle(new InlineUiDispatcher());
        lifecycle.Activate();
        var firstSession = lifecycle.CurrentSession!;
        var firstSelection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstPicker = new FolderPickerOperation(firstSelection.Task);
        var oldPickerTask = lifecycle.PickFolderAsync(() =>
        {
            firstStarted.TrySetResult();
            return Task.FromResult(firstPicker);
        }, firstSession.Token, firstSession.Token);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);

        lifecycle.Deactivate();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await oldPickerTask);

        lifecycle.Activate();
        var currentSession = lifecycle.CurrentSession!;
        var secondSelection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newPickerTask = lifecycle.PickFolderAsync(() =>
        {
            secondStarted.TrySetResult();
            return Task.FromResult(new FolderPickerOperation(secondSelection.Task));
        }, currentSession.Token, currentSession.Token);

        Assert.False(secondStarted.Task.IsCompleted);
        firstSelection.TrySetException(new IOException("synthetic late native-picker failure"));
        await firstPicker.LateCompletionObserved.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken);
        secondSelection.TrySetResult("current-selection");

        Assert.Equal("current-selection", await newPickerTask.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken: TestContext.Current.CancellationToken));
    }

    private sealed class InlineUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }
}
