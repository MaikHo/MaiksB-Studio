using Avalonia.ReactiveUI;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio;

/// <summary>The local workspace explorer window.</summary>
public sealed partial class MainWindow : ReactiveWindow<WorkspaceViewModel>
{
    private readonly IMarkdownFolderPicker _folderPicker;

    /// <summary>Creates the production window with its DI-composed presentation model and window-bound picker.</summary>
    public MainWindow(WorkspaceViewModel viewModel)
        : this(viewModel, window => new AvaloniaMarkdownFolderPicker(window)) { }

    /// <summary>Creates a window with an explicit picker fixture for headless interaction tests.</summary>
    internal MainWindow(WorkspaceViewModel viewModel, IMarkdownFolderPicker folderPicker)
        : this(viewModel, _ => folderPicker ?? throw new ArgumentNullException(nameof(folderPicker))) { }

    private MainWindow(WorkspaceViewModel viewModel, Func<MainWindow, IMarkdownFolderPicker> folderPickerFactory)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        AvaloniaXamlLoader.Load(this);
        ViewModel = viewModel;
        DataContext = viewModel;
        // The window composes the two native search fragments with their specialized presentation model.
        var searchView = this.FindControl<SearchView>("SearchInputView")!;
        searchView.ViewModel = viewModel.Search;
        searchView.DataContext = viewModel.Search;
        _folderPicker = folderPickerFactory(this);
        this.WhenActivated(disposables =>
        {
            viewModel.ActivateOperations();
            Disposable.Create(viewModel.DeactivateOperations).DisposeWith(disposables);
            viewModel.PickFolder.RegisterHandler(context =>
            {
                var initialPath = context.Input.OpenWorkspace ? viewModel.Copy.OpenWorkspace : viewModel.Copy.ImportFolder;
                var pending = _folderPicker.PickFolderAsync(initialPath, context.Input.CancellationToken);
                context.SetOutput(pending);
            }).DisposeWith(disposables);
        });
        Closing += (_, _) => viewModel.DeactivateOperations();
        Closed += (_, _) => _ = viewModel.DisposeSourceWatchersAsync();
    }

}
