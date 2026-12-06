using Avalonia.Threading;
using System.Reactive.Threading.Tasks;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio.Views;

/// <summary>Uses Avalonia's UI dispatcher for presenter state transitions.</summary>
internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public Task InvokeAsync(Action action)
    {
        if (CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    public Task<T> InvokeAsync<T>(Func<T> action) => CheckAccess()
        ? Task.FromResult(action())
        : Dispatcher.UIThread.InvokeAsync(action).GetTask();
}
