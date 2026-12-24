using System.Diagnostics;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio;

internal enum DesktopShutdownResult
{
    ReadyToExit,
    WaitingForCleanup,
    Failed
}

/// <summary>Orders one desktop close attempt across the existing window-operation and workspace-resource owners.</summary>
internal sealed class DesktopShutdownCoordinator
{
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly Func<IWorkspaceResources?> _captureResources;
    private readonly IUiDispatcher _dispatcher;
    private readonly TimeSpan _drainBudget;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private Task<DesktopShutdownResult>? _attempt;
    private IWorkspaceResources? _terminalResources;
    private Task? _terminalDisposal;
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
    internal Task<DesktopShutdownResult> RequestShutdownAsync()
    {
        TaskCompletionSource<DesktopShutdownResult> completion;
        lock (_gate)
        {
            if (_completed) return Task.FromResult(DesktopShutdownResult.ReadyToExit);
            if (_attempt is { IsCompleted: false }) return _attempt;
            if (!_operations.TryBeginShutdown()) return Task.FromResult(DesktopShutdownResult.WaitingForCleanup);
            completion = new TaskCompletionSource<DesktopShutdownResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _attempt = completion.Task;
        }

        _ = RunAttemptAsync(completion);
        return completion.Task;
    }

    private async Task RunAttemptAsync(TaskCompletionSource<DesktopShutdownResult> completion)
    {
        var started = _timeProvider.GetTimestamp();
        IWorkspaceResources? resources = null;
        Task? awaitedDrain = null;
        try
        {
            Task? terminalDisposal;
            lock (_gate) terminalDisposal = _terminalDisposal;
            if (terminalDisposal is not null)
            {
                _ = _terminalResources ?? throw new InvalidOperationException("Terminal owner disposal has no retained owner.");
                await terminalDisposal.WaitAsync(Remaining(started), _timeProvider);
                Complete(completion);
                return;
            }

            var transition = await _dispatcher.InvokeAsync(() =>
            {
                resources = _captureResources();
                return (OperationDrain: _operations.DeactivateAndDrainAsync(),
                    PickerDrain: _operations.WaitForNativePickerCompletionAsync());
            });

            Task watcherDrain = Task.CompletedTask;
            if (resources is not null)
            {
                try { watcherDrain = resources.StopWatchersAsync().AsTask(); }
                catch (Exception error) { watcherDrain = Task.FromException(error); }
            }

            awaitedDrain = Task.WhenAll(transition.OperationDrain, transition.PickerDrain, watcherDrain);
            ObserveFault(awaitedDrain);
            await awaitedDrain.WaitAsync(Remaining(started), _timeProvider);

            if (resources is not null)
            {
                Task disposal;
                try { disposal = resources.DisposeAsync().AsTask(); }
                catch (Exception error) { disposal = Task.FromException(error); }
                ObserveFault(disposal);
                lock (_gate)
                {
                    _terminalResources = resources;
                    _terminalDisposal = disposal;
                }
                await disposal.WaitAsync(Remaining(started), _timeProvider);
            }

            Complete(completion);
        }
        catch (TimeoutException)
        {
            Task? terminalDisposal;
            lock (_gate) terminalDisposal = _terminalDisposal;
            if (terminalDisposal?.IsFaulted == true)
            {
                Trace.TraceError("Terminal workspace disposal faulted before shutdown confirmation ({0}).",
                    terminalDisposal.Exception?.GetBaseException().GetType().Name ?? "UnknownException");
                completion.TrySetResult(DesktopShutdownResult.Failed);
                return;
            }

            if (terminalDisposal is null && awaitedDrain?.IsFaulted == true)
            {
                Trace.TraceError("A shutdown drain task faulted ({0}); the window remains open.",
                    awaitedDrain.Exception?.GetBaseException().GetType().Name ?? "UnknownException");
                await RecoverAndReportAsync(resources, completion, DesktopShutdownResult.Failed);
                return;
            }

            if (terminalDisposal is null)
            {
                Trace.TraceError("Ordered desktop shutdown exceeded its drain budget; the window remains open.");
                await RecoverAndReportAsync(resources, completion, DesktopShutdownResult.WaitingForCleanup);
            }
            else
            {
                if (terminalDisposal.IsCompletedSuccessfully)
                {
                    Complete(completion);
                    return;
                }
                Trace.TraceError("Terminal workspace disposal remains incomplete; the window remains open.");
                completion.TrySetResult(DesktopShutdownResult.WaitingForCleanup);
            }
        }
        catch (Exception error)
        {
            Task? terminalDisposal;
            lock (_gate) terminalDisposal = _terminalDisposal;
            if (terminalDisposal is not null)
            {
                // Once terminal disposal starts the owner cannot be revived or disposed a second time.
                Trace.TraceError("Terminal workspace disposal failed ({0}); ordered exit is refused.", error.GetType().Name);
                completion.TrySetResult(DesktopShutdownResult.Failed);
            }
            else
            {
                Trace.TraceError("Ordered desktop shutdown failed ({0}); the window remains open.", error.GetType().Name);
                await RecoverAndReportAsync(resources, completion, DesktopShutdownResult.Failed);
            }
        }
    }

    private void Complete(TaskCompletionSource<DesktopShutdownResult> completion)
    {
        lock (_gate) _completed = true;
        completion.TrySetResult(DesktopShutdownResult.ReadyToExit);
    }

    private TimeSpan Remaining(long started)
    {
        var remaining = _drainBudget - _timeProvider.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero) throw new TimeoutException("The desktop shutdown drain budget expired.");
        return remaining;
    }

    private async Task RecoverAndReportAsync(IWorkspaceResources? resources,
        TaskCompletionSource<DesktopShutdownResult> completion, DesktopShutdownResult result)
    {
        try { await ReactivateAsync(resources); }
        catch (Exception recoveryError)
        {
            Trace.TraceError("The window could not recover after an incomplete shutdown ({0}).", recoveryError.GetType().Name);
            result = DesktopShutdownResult.Failed;
        }
        _operations.ResumeAfterShutdownVeto();
        completion.TrySetResult(result);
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
