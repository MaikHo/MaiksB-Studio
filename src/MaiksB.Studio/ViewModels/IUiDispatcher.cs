namespace MaiksB.Studio.ViewModels;

/// <summary>UI handoff boundary used when the presenter publishes state from asynchronous operations.</summary>
public interface IUiDispatcher
{
    /// <summary>Whether the caller is currently on the presentation thread.</summary>
    bool CheckAccess();
    /// <summary>Schedules a non-awaitable presentation callback on the UI thread.</summary>
    void Post(Action action);
    /// <summary>Runs an action at the UI handoff and completes when it has run.</summary>
    Task InvokeAsync(Action action);
    /// <summary>Runs a value-producing action at the UI handoff and returns its result.</summary>
    Task<T> InvokeAsync<T>(Func<T> action);
}
