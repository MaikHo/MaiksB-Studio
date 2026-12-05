using Avalonia.ReactiveUI;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio;

/// <summary>The local workspace explorer window.</summary>
public sealed partial class MainWindow : ReactiveWindow<WorkspaceViewModel>
{
    private readonly IMarkdownFolderPicker _folderPicker;

    /// <summary>Creates a window with a default shell state for the XAML runtime loader.</summary>
    public MainWindow() : this(new WorkspaceViewModel()) { }

    /// <summary>Creates the main window with its view model and native folder-picker adapter.</summary>
    public MainWindow(WorkspaceViewModel viewModel) : this(viewModel, null) { }

    /// <summary>Creates the main window with an injectable folder picker for headless interaction tests.</summary>
    public MainWindow(WorkspaceViewModel viewModel, IMarkdownFolderPicker? folderPicker)
    {
        AvaloniaXamlLoader.Load(this);
        ViewModel = viewModel;
        DataContext = viewModel;
        _folderPicker = folderPicker ?? new AvaloniaMarkdownFolderPicker(this);
        this.WhenActivated(disposables =>
        {
            viewModel.ActivateOperations();
            Disposable.Create(viewModel.DeactivateOperations).DisposeWith(disposables);
            viewModel.PickFolder.RegisterHandler(async context =>
            {
                var initialPath = context.Input.OpenWorkspace ? viewModel.Copy.OpenWorkspace : viewModel.Copy.ImportFolder;
                Task<string?> pending;
                try { pending = _folderPicker.PickFolderAsync(initialPath, context.Input.CancellationToken); }
                catch
                {
                    context.Input.PickerCompletion.TrySetResult();
                    throw;
                }
                try
                {
                    var folder = await pending.WaitAsync(context.Input.CancellationToken);
                    context.Input.CancellationToken.ThrowIfCancellationRequested();
                    context.SetOutput(folder);
                }
                catch (OperationCanceledException) when (context.Input.CancellationToken.IsCancellationRequested)
                {
                }
                finally { _ = CompletePickerFlightAsync(pending, context.Input.PickerCompletion); }
            }).DisposeWith(disposables);
        });
        Closing += (_, _) => viewModel.DeactivateOperations();
        Closed += (_, _) => _ = viewModel.DisposeSourceWatchersAsync();
    }

    private static async Task CompletePickerFlightAsync(Task<string?> pending, TaskCompletionSource pickerCompletion)
    {
        try { await pending.ConfigureAwait(false); }
        catch (Exception) { /* Observe adapter failures without retaining their data. */ }
        finally { pickerCompletion.TrySetResult(); }
    }
}
