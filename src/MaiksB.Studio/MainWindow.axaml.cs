using Avalonia.ReactiveUI;
using Avalonia.Markup.Xaml;
using MaiksB.Studio.ViewModels;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio;

/// <summary>The main window for the empty workspace shell.</summary>
public sealed partial class MainWindow : ReactiveWindow<WorkspaceViewModel>
{
    /// <summary>Creates a window with a default shell state for the XAML runtime loader.</summary>
    public MainWindow() : this(new WorkspaceViewModel())
    {
    }

    /// <summary>Creates the main window with its view model.</summary>
    /// <param name="viewModel">The workspace shell state and commands.</param>
    public MainWindow(WorkspaceViewModel viewModel)
    {
        AvaloniaXamlLoader.Load(this);
        ViewModel = viewModel;
        DataContext = viewModel;
    }

    private async void ImportFolderClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = ViewModel?.Copy.ImportFolder
        });
        if (folders.Count == 1 && folders[0].Path.IsFile)
            await ViewModel!.ImportFolderAsync(folders[0].Path.LocalPath);
    }
}
