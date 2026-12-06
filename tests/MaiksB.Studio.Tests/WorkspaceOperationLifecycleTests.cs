using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceOperationLifecycleTests
{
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
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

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
        await firstPicker.LateCompletionObserved.WaitAsync(TimeSpan.FromSeconds(3));
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        secondSelection.TrySetResult("current-selection");

        Assert.Equal("current-selection", await newPickerTask.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    private sealed class InlineUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }
}
