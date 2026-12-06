using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio.Sources;

/// <summary>Separates the native folder dialog from scanning for UI testing.</summary>
public interface IMarkdownFolderPicker
{
    /// <summary>Returns a selected local folder, or null if the user dismissed the dialog.</summary>
    FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken);
}

/// <summary>Owns one native folder-picker task and observes a late completion after its caller is cancelled.</summary>
public sealed class FolderPickerOperation
{
    private readonly Task<string?> _selection;
    private readonly TaskCompletionSource _lateCompletionObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _observationStarted;

    /// <summary>Wraps the task returned by one native or controlled folder picker.</summary>
    public FolderPickerOperation(Task<string?> selection) =>
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));

    internal Task LateCompletionObserved => _lateCompletionObserved.Task;

    /// <summary>Waits for a selection while preserving the operation's lifetime through native-dialog cancellation.</summary>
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

/// <summary>Avalonia adapter for one explicit local folder selection.</summary>
public sealed class AvaloniaMarkdownFolderPicker(Window owner) : IMarkdownFolderPicker
{
    /// <inheritdoc />
    public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken) =>
        new(PickFolderCoreAsync(title, cancellationToken));

    private async Task<string?> PickFolderCoreAsync(string title, CancellationToken cancellationToken)
    {
        // Avalonia's native picker API has no cancellation token. Keep this operation active until the native
        // dialog itself closes, then honor cancellation before handing the selection to the scanner.
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = title
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (folders.Count == 0) return null;
        if (folders.Count != 1 || !folders[0].Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local folder.");
        return folders[0].Path.LocalPath;
    }
}
