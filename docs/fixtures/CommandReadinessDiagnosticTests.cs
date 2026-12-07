using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Reactive.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class CommandReadinessDiagnosticTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task WorkspaceIdleAndFinishedAwaitCanPrecedeReactiveCommandReadiness()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var scheduler = new HeldOutputScheduler();
        using var busy = new BehaviorSubject<bool>(false);
        using var selected = new BehaviorSubject<bool>(true);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var command = ReactiveCommand.CreateFromTask<int>(async () =>
        {
            busy.OnNext(true);
            await released.Task;
            busy.OnNext(false);
            return 42;
        }, busy.CombineLatest(selected, (active, hasSelection) => !active && hasSelection), outputScheduler: scheduler);
        var executing = false;
        using var executionState = command.IsExecuting.Subscribe(value => executing = value);
        Assert.True(((ICommand)command).CanExecute(null));

        var completion = command.Execute().ToTask();
        scheduler.Drain();
        Assert.True(executing);
        Assert.True(busy.Value);
        selected.OnNext(false);
        selected.OnNext(true);

        released.SetResult();
        Assert.Equal(42, await completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(busy.Value);
        Assert.True(selected.Value);
        Assert.True(executing);
        // Falsche Testannahme gezielt reproduziert: Task und Anwendung sind fertig, der Command noch nicht.
        Assert.False(((ICommand)command).CanExecute(null));

        var readiness = command.CanExecute.FirstAsync(value => value).ToTask();
        while (!readiness.IsCompleted)
        {
            await scheduler.RunOneAsync();
        }

        Assert.True(await readiness.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(executing);
        Assert.True(((ICommand)command).CanExecute(null));
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public void LoadedDrainDoesNotFlushBackgroundNotifications()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var delivered = false;
        Dispatcher.UIThread.Post(() => delivered = true, DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.False(delivered);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        Assert.True(delivered);
    }

    private sealed class HeldOutputScheduler : IScheduler
    {
        private readonly ConcurrentQueue<Action> _pending = new();
        private readonly SemaphoreSlim _count = new(0);
        public DateTimeOffset Now => DateTimeOffset.UtcNow;

        public IDisposable Schedule<TState>(TState state, Func<IScheduler, TState, IDisposable> action)
        {
            var subscription = new SerialDisposable();
            _pending.Enqueue(() =>
            {
                if (!subscription.IsDisposed) subscription.Disposable = action(this, state);
            });
            _count.Release();
            return subscription;
        }

        public IDisposable Schedule<TState>(TState state, TimeSpan dueTime, Func<IScheduler, TState, IDisposable> action) =>
            throw new NotSupportedException();

        public IDisposable Schedule<TState>(TState state, DateTimeOffset dueTime, Func<IScheduler, TState, IDisposable> action) =>
            throw new NotSupportedException();

        public void Drain()
        {
            while (_count.Wait(0)) Take();
        }

        public async Task RunOneAsync()
        {
            Assert.True(await _count.WaitAsync(TimeSpan.FromSeconds(5)), "Keine ausstehende Scheduler-Zustellung.");
            Take();
        }

        private void Take()
        {
            Assert.True(_pending.TryDequeue(out var run));
            run();
        }
    }
}
