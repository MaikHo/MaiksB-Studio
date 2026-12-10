namespace MaiksB.Studio.Sources;

/// <summary>Owns a native picker task and observes late completion after its caller is cancelled.</summary>
public abstract class NativePathPickerOperation
{
    private readonly Task<string?> _selection;
    private readonly TaskCompletionSource _lateCompletionObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _observationStarted;

    /// <summary>Wraps the path-or-cancel result returned by one native or controlled picker.</summary>
    protected NativePathPickerOperation(Task<string?> selection) =>
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));

    internal Task LateCompletionObserved => _lateCompletionObserved.Task;

    /// <summary>Waits for the selected path while preserving the operation through native-dialog cancellation.</summary>
    internal async Task<string?> AwaitSelectionAsync(CancellationToken operationToken, CancellationToken sessionToken)
    {
        try
        {
            var selection = await _selection.WaitAsync(operationToken);
            _lateCompletionObserved.TrySetResult();
            return selection;
        }
        catch (OperationCanceledException) when (operationToken.IsCancellationRequested)
        {
            try
            {
                _ = await _selection.WaitAsync(sessionToken);
                _lateCompletionObserved.TrySetResult();
            }
            catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
            {
                ObserveLateCompletion();
            }
            catch (Exception)
            {
                // The cancelled picker result is observed; cancellation owns the operation.
                ObserveLateCompletion();
            }

            throw;
        }
        catch
        {
            _lateCompletionObserved.TrySetResult();
            throw;
        }
    }

    private void ObserveLateCompletion()
    {
        if (Interlocked.Exchange(ref _observationStarted, 1) != 0) return;
        _ = _selection.ContinueWith(completed =>
        {
            _ = completed.Exception;
            _lateCompletionObserved.TrySetResult();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
