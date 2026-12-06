using System.Diagnostics;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio;

/// <summary>Orders one desktop close attempt across the existing window-operation and workspace-resource owners.</summary>
internal sealed class DesktopShutdownCoordinator
{
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly Func<IWorkspaceResources?> _captureResources;
    private readonly IUiDispatcher _dispatcher;
    private readonly TimeSpan _drainBudget;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private Task<bool>? _attempt;
    private bool _completed;

    internal DesktopShutdownCoordinator(WorkspaceOperationLifecycle operations,
        Func<IWorkspaceResources?> captureResources, IUiDispatcher dispatcher, TimeSpan drainBudget,
        TimeProvider? timeProvider = null)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _captureResources = captureResources ?? throw new ArgumentNullException(nameof(captureResources));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        if (drainBudget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(drainBudget));
        _drainBudget = drainBudget;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Runs a single bounded attempt; concurrent close requests share the same task.</summary>
    internal Task<bool> RequestShutdownAsync()
    {
        TaskCompletionSource<bool> completion;
        lock (_gate)
        {
            if (_completed) return Task.FromResult(true);
            if (_attempt is { IsCompleted: false }) return _attempt;
            completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _attempt = completion.Task;
        }

        _ = RunAttemptAsync(completion);
        return completion.Task;
    }

    private async Task RunAttemptAsync(TaskCompletionSource<bool> completion)
    {
        var started = _timeProvider.GetTimestamp();
        IWorkspaceResources? resources = null;
        Task operationDrain = Task.CompletedTask;
        Task pickerDrain = Task.CompletedTask;
        Task watcherDrain = Task.CompletedTask;
        var finalOwnerDisposalStarted = false;

        try
        {
            var transition = await _dispatcher.InvokeAsync(() =>
            {
                resources = _captureResources();
                return (OperationDrain: _operations.DeactivateAndDrainAsync(),
                    PickerDrain: _operations.WaitForNativePickerCompletionAsync());
            });
            operationDrain = transition.OperationDrain;
            pickerDrain = transition.PickerDrain;

            if (resources is not null)
            {
                try { watcherDrain = resources.StopWatchersAsync().AsTask(); }
                catch (Exception error) { watcherDrain = Task.FromException(error); }
            }

            var drain = Task.WhenAll(operationDrain, pickerDrain, watcherDrain);
            ObserveFault(drain);
            await drain.WaitAsync(Remaining(started), _timeProvider);

            if (resources is not null)
            {
                finalOwnerDisposalStarted = true;
                var disposal = resources.DisposeAsync().AsTask();
                ObserveFault(disposal);
                await disposal.WaitAsync(Remaining(started), _timeProvider);
            }

            lock (_gate) _completed = true;
            completion.TrySetResult(true);
        }
        catch (Exception error)
        {
            if (finalOwnerDisposalStarted)
            {
                // Operation, picker, and watcher drains are already confirmed. The production owner has no
                // active children at this point; observe its terminal disposal failure without reviving it.
                Trace.TraceError("The drained workspace owner did not finish terminal disposal ({0}); shutdown continues.", error.GetType().Name);
                lock (_gate) _completed = true;
                completion.TrySetResult(true);
                return;
            }

            Trace.TraceError("Ordered desktop shutdown did not complete ({0}); the window remains open.", error.GetType().Name);
            try { await ReactivateAsync(resources); }
            catch (Exception recoveryError)
            {
                Trace.TraceError("The window could not recover after an incomplete shutdown ({0}).", recoveryError.GetType().Name);
            }
            completion.TrySetResult(false);
        }
    }

    private TimeSpan Remaining(long started)
    {
        var remaining = _drainBudget - _timeProvider.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero) throw new TimeoutException("The desktop shutdown drain budget expired.");
        return remaining;
    }

    private async Task ReactivateAsync(IWorkspaceResources? resources)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            try { resources?.Activate(); }
            catch (Exception error)
            {
                Trace.TraceError("Workspace resources could not resume after an incomplete shutdown ({0}).", error.GetType().Name);
            }

            try { _operations.Activate(); }
            catch (Exception error)
            {
                Trace.TraceError("Window operations could not resume after an incomplete shutdown ({0}).", error.GetType().Name);
            }
        });
    }

    private static void ObserveFault(Task task) => _ = task.ContinueWith(completed =>
    {
        _ = completed.Exception;
    }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);
}
