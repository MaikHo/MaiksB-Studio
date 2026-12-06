using MaiksB.Studio.Infrastructure.Sources;
using Avalonia.Threading;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

/// <summary>Controls work only at the real Avalonia UI handoff used by presentation workflows.</summary>
internal sealed class TestAvaloniaUiDispatcher : IUiDispatcher
{
    private Barrier? _nextBarrier;
    private Barrier? _nextCompletionBarrier;
    private Exception? _nextFailure;

    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();
    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public Barrier PauseNextInvoke()
    {
        var barrier = new Barrier();
        if (Interlocked.CompareExchange(ref _nextBarrier, barrier, null) is not null)
            throw new InvalidOperationException("A dispatcher barrier is already armed.");
        return barrier;
    }

    public Barrier PauseNextInvokeCompletion()
    {
        var barrier = new Barrier();
        if (Interlocked.CompareExchange(ref _nextCompletionBarrier, barrier, null) is not null)
            throw new InvalidOperationException("A dispatcher completion barrier is already armed.");
        return barrier;
    }

    public void FailNextInvoke(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (Interlocked.CompareExchange(ref _nextFailure, error, null) is not null)
            throw new InvalidOperationException("A dispatcher failure is already armed.");
    }

    public Task InvokeAsync(Action action)
    {
        if (CheckAccess())
        {
            action();
            return WaitAtCompletionBoundaryAsync();
        }
        return InvokeOnUiAsync(action);
    }

    public Task<T> InvokeAsync<T>(Func<T> action) => CheckAccess()
        ? Task.FromResult(action())
        : InvokeOnUiAsync(action);

    private async Task InvokeOnUiAsync(Action action)
    {
        await WaitAtBoundaryAsync().ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(action).GetTask().ConfigureAwait(false);
        await WaitAtCompletionBoundaryAsync().ConfigureAwait(false);
    }

    private async Task<T> InvokeOnUiAsync<T>(Func<T> action)
    {
        await WaitAtBoundaryAsync().ConfigureAwait(false);
        return await Dispatcher.UIThread.InvokeAsync(action).GetTask().ConfigureAwait(false);
    }

    private async Task WaitAtBoundaryAsync()
    {
        var failure = Interlocked.Exchange(ref _nextFailure, null);
        if (failure is not null) throw failure;
        var barrier = Interlocked.Exchange(ref _nextBarrier, null);
        if (barrier is null) return;
        barrier.Entered.TrySetResult();
        await barrier.Release.Task.ConfigureAwait(false);
    }

    private async Task WaitAtCompletionBoundaryAsync()
    {
        var barrier = Interlocked.Exchange(ref _nextCompletionBarrier, null);
        if (barrier is null) return;
        barrier.Entered.TrySetResult();
        await barrier.Release.Task.ConfigureAwait(false);
    }

    internal sealed class Barrier
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

internal sealed class RecordingWorkspaceResourcesFactory(IWorkspaceResourcesFactory inner) : IWorkspaceResourcesFactory
{
    private readonly object _gate = new();
    private readonly List<IWorkspaceResources> _created = [];

    public IReadOnlyList<IWorkspaceResources> Created
    {
        get { lock (_gate) return _created.ToArray(); }
    }

    public IWorkspaceResources Create(IWorkspaceSession session, IReadOnlyList<SourceGrant> grants,
        CancellationToken cancellationToken)
    {
        var resources = inner.Create(session, grants, cancellationToken);
        lock (_gate) _created.Add(resources);
        return resources;
    }
}
