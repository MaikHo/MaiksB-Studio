using Avalonia.ReactiveUI;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio;

/// <summary>The local workspace explorer window.</summary>
public sealed partial class MainWindow : ReactiveWindow<WorkspaceViewModel>
{
    private readonly IMarkdownFolderPicker _folderPicker;
    private CancellationTokenSource? _activeImport;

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
        Closing += (_, _) => _activeImport?.Cancel();
        Closed += (_, _) => _ = ViewModel?.DisposeSourceWatchersAsync();
    }

    private async void ImportFolderClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        try { await BeginImportAsync(); }
        catch (Exception)
        {
            try { await ViewModel!.RecordImportOutcomeAsync(ScanStatus.Failed, "ui-adapter-error"); }
            catch (Exception) { /* Event handlers must not leak native/UI failures to the process dispatcher. */ }
        }
    }

    private void CancelImportClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => CancelImport();

    private async void OpenWorkspaceClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        await BeginWorkspaceOpenAsync();
    }

    /// <summary>Runs the native picker before opening the selected local workspace.</summary>
    public async Task BeginWorkspaceOpenAsync()
    {
        if (_activeImport is not null) return;
        var cancellation = new CancellationTokenSource(); _activeImport = cancellation;
        try
        {
            this.FindControl<Button>("OpenWorkspaceButton")!.IsEnabled = false;
            this.FindControl<Button>("ImportButton")!.IsEnabled = false;
            this.FindControl<Button>("CancelImportButton")!.IsEnabled = true;
            var folder = await _folderPicker.PickFolderAsync(ViewModel!.Copy.OpenWorkspace, cancellation.Token);
            if (folder is not null) await ViewModel.OpenWorkspaceAsync(folder, cancellation.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { ViewModel!.ReportExplorerError(); }
        finally
        {
            if (ReferenceEquals(_activeImport, cancellation)) _activeImport = null;
            cancellation.Dispose();
            try
            {
                this.FindControl<Button>("OpenWorkspaceButton")!.IsEnabled = true;
                this.FindControl<Button>("ImportButton")!.IsEnabled = true;
                this.FindControl<Button>("CancelImportButton")!.IsEnabled = false;
            }
            catch (Exception) { }
        }
    }

    private async void SearchClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        try { await ViewModel!.SearchAsync(); } catch (Exception) { ViewModel!.ReportExplorerError(); }
    }

    private async void ReindexClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        try { await ViewModel!.ReindexAsync(); } catch (Exception) { ViewModel!.ReportExplorerError(); }
    }

    private async void RevokeClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        try { await ViewModel!.RevokeSelectedSourceAsync(); } catch (Exception) { ViewModel!.ReportExplorerError(); }
    }

    private async void OpenResultClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        try { await ViewModel!.OpenSelectedHitAsync(); } catch (Exception) { ViewModel!.ReportExplorerError(); }
    }

    /// <summary>Cancels the active folder picker or scan.</summary>
    public void CancelImport() => _activeImport?.Cancel();

    /// <summary>Runs at most one picker-plus-scan operation and contains all UI adapter errors.</summary>
    public async Task BeginImportAsync()
    {
        if (_activeImport is not null) return;
        var cancellation = new CancellationTokenSource();
        _activeImport = cancellation;
        try
        {
            this.FindControl<Button>("ImportButton")!.IsEnabled = false;
            this.FindControl<Button>("OpenWorkspaceButton")!.IsEnabled = false;
            this.FindControl<Button>("CancelImportButton")!.IsEnabled = true;
            var folder = await _folderPicker.PickFolderAsync(ViewModel!.Copy.ImportFolder, cancellation.Token);
            if (folder is null) return;
            await ViewModel.ImportFolderAsync(folder, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            await ViewModel!.RecordImportOutcomeAsync(ScanStatus.Cancelled, "cancelled");
        }
        catch (Exception)
        {
            // Native picker and unexpected adapter errors are deliberately kept out of logs and the UI.
            await ViewModel!.RecordImportOutcomeAsync(ScanStatus.Failed, "picker-or-adapter-error");
        }
        finally
        {
            if (ReferenceEquals(_activeImport, cancellation)) _activeImport = null;
            cancellation.Dispose();
            try
            {
                this.FindControl<Button>("ImportButton")!.IsEnabled = true;
                this.FindControl<Button>("OpenWorkspaceButton")!.IsEnabled = true;
                this.FindControl<Button>("CancelImportButton")!.IsEnabled = false;
            }
            catch (Exception) { /* The window may already have closed during picker cancellation. */ }
        }
    }
}
