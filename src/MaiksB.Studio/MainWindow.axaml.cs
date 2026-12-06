using Avalonia.ReactiveUI;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio;

/// <summary>The local desktop shell composing workspace, source, search, and document views.</summary>
public sealed partial class MainWindow : ReactiveWindow<DesktopShellViewModel>
{
    private readonly IMarkdownFolderPicker _folderPicker;

    /// <summary>Creates the production window from the specialized module instances.</summary>
    public MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager)
        : this(workspace, search, document, sourceManager, window => new AvaloniaMarkdownFolderPicker(window)) { }

    internal MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager, IMarkdownFolderPicker folderPicker)
        : this(workspace, search, document, sourceManager,
            _ => folderPicker ?? throw new ArgumentNullException(nameof(folderPicker))) { }

    private MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager, Func<MainWindow, IMarkdownFolderPicker> folderPickerFactory)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(sourceManager);
        AvaloniaXamlLoader.Load(this);
        ViewModel = new DesktopShellViewModel(workspace, search, sourceManager, document);
        DataContext = ViewModel;
        var workspaceView = this.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
        workspaceView.ViewModel = workspace;
        workspaceView.DataContext = workspace;
        var searchView = this.FindControl<SearchView>("SearchInputView")!;
        searchView.ViewModel = search;
        searchView.DataContext = search;
        var sourceView = this.FindControl<SourceManagerView>("SourceManagerView")!;
        sourceView.ViewModel = sourceManager;
        sourceView.DataContext = sourceManager;
        var documentView = this.FindControl<DocumentView>("DocumentView")!;
        documentView.ViewModel = document;
        documentView.DataContext = document;
        documentView.Search = search;
        _folderPicker = folderPickerFactory(this);
        this.WhenActivated(disposables =>
        {
            ViewModel.Operations.Deactivate();
            ViewModel.Operations.Activate();
            ViewModel.Presentation.CaptureOwner().Resources?.Activate();
            Disposable.Create(ViewModel.Operations.Deactivate).DisposeWith(disposables);
            workspace.PickFolder.RegisterHandler(context =>
            {
                var pending = _folderPicker.PickFolderAsync(workspace.OpenWorkspaceLabel, context.Input.CancellationToken);
                context.SetOutput(pending);
            }).DisposeWith(disposables);
            sourceManager.PickFolder.RegisterHandler(context =>
            {
                var initialPath = sourceManager.ImportLabel;
                var pending = _folderPicker.PickFolderAsync(initialPath, context.Input.CancellationToken);
                context.SetOutput(pending);
            }).DisposeWith(disposables);
        });
        Closing += (_, _) => ViewModel.Operations.Deactivate();
        Closed += (_, _) => _ = sourceManager.DisposeWatchersAsync();
    }
}
