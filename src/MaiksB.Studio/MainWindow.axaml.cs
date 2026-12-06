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
public sealed partial class MainWindow : ReactiveWindow<WorkspaceExplorerViewModel>
{
    private readonly IMarkdownFolderPicker _folderPicker;

    /// <summary>Creates the production window with its DI-composed presentation model and window-bound picker.</summary>
    public MainWindow(WorkspaceViewModel workspace, WorkspaceExplorerViewModel explorer)
        : this(workspace, explorer, window => new AvaloniaMarkdownFolderPicker(window)) { }

    /// <summary>Creates a window with an explicit picker fixture for headless interaction tests.</summary>
    internal MainWindow(WorkspaceViewModel workspace, WorkspaceExplorerViewModel explorer, IMarkdownFolderPicker folderPicker)
        : this(workspace, explorer, _ => folderPicker ?? throw new ArgumentNullException(nameof(folderPicker))) { }

    private MainWindow(WorkspaceViewModel workspace, WorkspaceExplorerViewModel explorer,
        Func<MainWindow, IMarkdownFolderPicker> folderPickerFactory)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(explorer);
        AvaloniaXamlLoader.Load(this);
        ViewModel = explorer;
        DataContext = explorer;
        var workspaceView = this.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        workspaceView.ViewModel = workspace;
        workspaceView.DataContext = workspace;
        var searchView = this.FindControl<SearchView>("SearchInputView")!;
        searchView.ViewModel = explorer.Search;
        searchView.DataContext = explorer.Search;
        _folderPicker = folderPickerFactory(this);
        this.WhenActivated(disposables =>
        {
            explorer.ActivateOperations();
            Disposable.Create(explorer.DeactivateOperations).DisposeWith(disposables);
            workspace.PickFolder.RegisterHandler(context =>
            {
                var pending = _folderPicker.PickFolderAsync(workspace.OpenWorkspaceLabel, context.Input.CancellationToken);
                context.SetOutput(pending);
            }).DisposeWith(disposables);
            explorer.PickFolder.RegisterHandler(context =>
            {
                var initialPath = context.Input.OpenWorkspace ? explorer.Copy.OpenWorkspace : explorer.Copy.ImportFolder;
                var pending = _folderPicker.PickFolderAsync(initialPath, context.Input.CancellationToken);
                context.SetOutput(pending);
            }).DisposeWith(disposables);
        });
        Closing += (_, _) => explorer.DeactivateOperations();
        Closed += (_, _) => _ = explorer.DisposeSourceWatchersAsync();
    }

}
