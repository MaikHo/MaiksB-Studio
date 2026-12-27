using Avalonia.ReactiveUI;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Styling;
using MaiksB.Studio.Sources;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Diagnostics;

namespace MaiksB.Studio;

/// <summary>The local desktop shell composing workspace, source, search, and document views.</summary>
public sealed partial class MainWindow : ReactiveWindow<DesktopShellViewModel>
{
    private readonly IMarkdownFolderPicker _folderPicker;
    private IDisposable? _localProviderLanguageBinding;
    private bool _closeApproved;
    private double _expandedPanelWidth = 430;
    private string? _activePanelToggle;
    private bool _wideDock;

    internal event Action? CloseRequested;

    /// <summary>Creates the production window from the specialized module instances.</summary>
    public MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager, LocalModelProviderViewModel localProviders)
        : this(workspace, search, document, sourceManager, localProviders, null, true,
            window => new AvaloniaMarkdownFolderPicker(window)) { }

    /// <summary>Creates the production window including the workspace-bound notes module.</summary>
    internal MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager, LocalModelProviderViewModel localProviders, NotesViewModel notes, LocalChatPanelViewModel? chat = null)
        : this(workspace, search, document, sourceManager, localProviders, notes, true,
            window => new AvaloniaMarkdownFolderPicker(window), chat) { }

    /// <summary>Creates a provider-free headless fixture window; production composition supplies the provider module.</summary>
    internal MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager)
        : this(workspace, search, document, sourceManager, null, null, false,
            window => new AvaloniaMarkdownFolderPicker(window)) { }

    internal MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager, IMarkdownFolderPicker folderPicker)
        : this(workspace, search, document, sourceManager, null, null, false,
            _ => folderPicker ?? throw new ArgumentNullException(nameof(folderPicker))) { }

    private MainWindow(WorkspaceViewModel workspace, SearchViewModel search, DocumentViewModel document,
        SourceManagerViewModel sourceManager, LocalModelProviderViewModel? localProviders, NotesViewModel? notes,
        bool requireBookmarks,
        Func<MainWindow, IMarkdownFolderPicker> folderPickerFactory, LocalChatPanelViewModel? chat = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(sourceManager);
        if (requireBookmarks && document.Bookmarks is null)
            throw new InvalidOperationException("The production desktop composition must provide the bookmark module.");
        if (requireBookmarks && localProviders is null)
            throw new InvalidOperationException("The production desktop composition must provide the local-provider module.");
        AvaloniaXamlLoader.Load(this);
        SizeChanged += (_, args) =>
        {
            ApplyCompactChrome(args.NewSize.Width);
            ApplyDockLayout(args.NewSize.Width);
        };
        ApplyCompactChrome(Width);
        ViewModel = new DesktopShellViewModel(workspace, search, sourceManager, document, document.Bookmarks, localProviders, notes, chat);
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
        var bookmarkView = documentView.FindControl<BookmarkView>("BookmarkView")!;
        bookmarkView.ViewModel = document.Bookmarks;
        bookmarkView.DataContext = document.Bookmarks;
        if (document.Bookmarks is null)
            documentView.FindControl<TabItem>("BookmarkTab")!.IsVisible = false;
        var sourceBrowserView = documentView.FindControl<SourceBrowserView>("SourceBrowserView")!;
        sourceBrowserView.ViewModel = document.Browser ?? throw new InvalidOperationException("The document module has no source browser.");
        sourceBrowserView.DataContext = document.Browser;
        var chatView = this.FindControl<LocalChatPanelView>("ChatView")!;
        chatView.ViewModel = chat;
        chatView.DataContext = chat;
        var localProviderView = this.FindControl<LocalModelProviderView>("LocalProviderView")!;
        localProviderView.ViewModel = localProviders;
        localProviderView.DataContext = localProviders;
        if (localProviders is not null)
        {
            _localProviderLanguageBinding = workspace.Presentation.WhenAnyValue(owner => owner.Language)
                .DistinctUntilChanged()
                .Subscribe(language =>
                {
                    localProviders.Language = language;
                    if (chat is not null) chat.Language = language;
                });
            Closed += (_, _) =>
            {
                chat?.Dispose();
                _localProviderLanguageBinding?.Dispose();
                _localProviderLanguageBinding = null;
            };
        }
        var notesView = this.FindControl<NotesView>("NotesView")!;
        notesView.ViewModel = notes;
        notesView.DataContext = notes;
        foreach (var (close, toggle) in new[]
        {
            ("CloseNotesPanel", "NotesToggle"), ("CloseLocalProviderPanel", "LocalProviderToggle"),
            ("CloseChatPanel", "ChatToggle")
        })
        {
            this.FindControl<Button>(close)!.Click += (_, _) =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (_activePanelToggle is null) this.FindControl<Button>(toggle)?.Focus(NavigationMethod.Tab);
                }, DispatcherPriority.Input);
        }
        _folderPicker = folderPickerFactory(this);
        this.WhenActivated(disposables =>
        {
            var host = this.FindControl<ContentControl>("ResearchHost")!;
            workspace.Presentation.WhenAnyValue(owner => owner.Language)
                .Subscribe(ViewModel!.ApplyResearchLanguage).DisposeWith(disposables);
            ViewModel.WhenAnyValue(shell => shell.Research)
                .Subscribe(editor => host.Content = editor is null ? null :
                    new ResearchExperimentsView { DataContext = editor })
                .DisposeWith(disposables);
            Disposable.Create(() => host.Content = null).DisposeWith(disposables);
            var learningHost = this.FindControl<ContentControl>("LearningHost")!;
            ViewModel.WhenAnyValue(shell => shell.Learning)
                .Subscribe(editor => learningHost.Content = editor is null ? null :
                    new LearningPathsView { DataContext = editor })
                .DisposeWith(disposables);
            Disposable.Create(() => learningHost.Content = null).DisposeWith(disposables);
            ViewModel!.WhenAnyValue(shell => shell.ThemeMode)
                .Subscribe(ApplyThemeMode)
                .DisposeWith(disposables);
            ViewModel!.Setup.WhenAnyValue(setup => setup.IsOpen, setup => setup.IsSourceStep)
                .Skip(1)
                .DistinctUntilChanged()
                .Subscribe(state => Dispatcher.UIThread.Post(() =>
                {
                    if (state.Item1)
                    {
                        var target = state.Item2
                            ? this.FindControl<Button>("SetupImportSourceButton")
                            : this.FindControl<Button>("SetupChooseWorkspaceButton");
                        if (target?.IsVisible == true && target.IsEnabled)
                            target.Focus(NavigationMethod.Tab, KeyModifiers.None);
                    }
                    else this.FindControl<Button>("SetupEntryButton")?.Focus(NavigationMethod.Tab, KeyModifiers.None);
                }))
                .DisposeWith(disposables);
            var chatOpen = chat is null ? Observable.Return(false) : chat.WhenAnyValue(panel => panel.IsEnabled);
            ViewModel.WhenAnyValue(shell => shell.IsNotesPanelOpen, shell => shell.IsLocalProviderPanelOpen)
                .CombineLatest(chatOpen, (modules, activeChat) => (modules.Item1, modules.Item2, activeChat))
                .DistinctUntilChanged()
                .Subscribe(_ => ApplyDockLayout(Bounds.Width > 0 ? Bounds.Width : Width))
                .DisposeWith(disposables);
            // The navigation layout keeps source state owned by the window even when
            // the content presenter has not yet been realized (e.g. the welcome view).
            sourceManager.Activator.Activate().DisposeWith(disposables);
            ViewModel!.Operations.Deactivate();
            ViewModel.Operations.Activate();
            ViewModel.Presentation.CaptureOwner().Resources?.Activate();
            Disposable.Create(ViewModel.Operations.Deactivate).DisposeWith(disposables);
            workspace.PickFolder.RegisterHandler(context =>
            {
                var operationToken = context.Input.CancellationToken;
                var picker = _folderPicker.PickFolderAsync(workspace.OpenWorkspaceLabel, operationToken);
                var pending = new FolderPickerOperation(
                    AwaitWorkspacePickerAndRestoreFocusAsync(picker, operationToken));
                context.SetOutput(pending);
            }).DisposeWith(disposables);
            sourceManager.PickFolder.RegisterHandler(context =>
            {
                var initialPath = sourceManager.ImportLabel;
                var operationToken = context.Input.CancellationToken;
                var picker = _folderPicker.PickFolderAsync(initialPath, operationToken);
                var pending = new FolderPickerOperation(AwaitSourcePickerAndRestoreFocusAsync(picker, operationToken));
                context.SetOutput(pending);
            }).DisposeWith(disposables);
        });
        Closing += OnClosing;
    }

    // The title is already in the native window frame. Hide only the duplicate
    // chrome label at narrow widths, not a feature action or accessible control.
    private void ApplyCompactChrome(double width)
    {
        var compact = width < 760;
        this.FindControl<TextBlock>("AppTitle")!.IsVisible = !compact;
        this.FindControl<WorkspaceView>("WorkspaceSelectionView")!.MaxWidth = compact ? 245 : 320;
        this.FindControl<TextBlock>("ThemeLabelText")!.IsVisible = !compact;
        this.FindControl<ComboBox>("ThemeModeSelector")!.Width = compact ? 112 : 150;
    }

    // View-only layout. Existing commands own panel switching and dirty/storage guards.
    private void ApplyDockLayout(double width)
    {
        var shell = ViewModel;
        if (shell is null) return;
        var grid = this.FindControl<Grid>("ShellContent")!;
        var primary = this.FindControl<Grid>("PrimaryContent")!;
        var dock = this.FindControl<Grid>("DockedPanel")!;
        var divider = this.FindControl<GridSplitter>("PanelDivider")!;
        var active = shell.IsNotesPanelOpen ? "NotesToggle" :
            shell.IsLocalProviderPanelOpen ? "LocalProviderToggle" :
            shell.Chat?.IsEnabled == true ? "ChatToggle" : null;
        var wide = active is not null && width >= 1120;
        var column = grid.ColumnDefinitions[2];
        if (_wideDock && column.ActualWidth >= 360 && column.ActualWidth <= 560)
            _expandedPanelWidth = column.ActualWidth;
        var previousToggle = _activePanelToggle;
        _activePanelToggle = active;
        _wideDock = wide;
        if (active is null && previousToggle is not null &&
            (dock.IsKeyboardFocusWithin || divider.IsKeyboardFocusWithin))
            this.FindControl<Button>(previousToggle)?.Focus(NavigationMethod.Tab);
        if (active is not null && !wide && primary.IsKeyboardFocusWithin)
            this.FindControl<Button>(active)?.Focus(NavigationMethod.Tab);
        if (!wide && divider.IsKeyboardFocusWithin && active is not null)
            this.FindControl<Button>(active)?.Focus(NavigationMethod.Tab);

        column.MinWidth = 0;
        column.MaxWidth = double.PositiveInfinity;
        grid.ColumnDefinitions[0].Width = new GridLength(active is null || wide ? 1 : 0, GridUnitType.Star);
        grid.ColumnDefinitions[1].Width = new GridLength(wide ? 6 : 0);
        column.Width = active is null ? new GridLength(0) : wide
            ? new GridLength(Math.Clamp(_expandedPanelWidth, 360, Math.Min(560, width - 748)))
            : new GridLength(1, GridUnitType.Star);
        if (wide)
        {
            column.MinWidth = 360;
            column.MaxWidth = Math.Min(560, width - 748);
        }
        primary.IsVisible = active is null || wide;
        dock.IsVisible = active is not null;
        divider.IsVisible = wide;
    }

    private async Task<string?> AwaitWorkspacePickerAndRestoreFocusAsync(
        FolderPickerOperation picker, CancellationToken operationToken)
    {
        var selectedFolder = await picker.AwaitSelectionAsync(CancellationToken.None, CancellationToken.None);
        if (selectedFolder is null && !operationToken.IsCancellationRequested)
            RestoreSetupWorkspaceFocusAfterOpenCompletes(operationToken);
        return selectedFolder;
    }

    private void RestoreSetupWorkspaceFocusAfterOpenCompletes(CancellationToken operationToken)
    {
        var command = ViewModel?.Setup.OpenWorkspaceCommand;
        if (command is null) return;

        command.IsExecuting
            .Where(isExecuting => !isExecuting)
            .Take(1)
            .Subscribe(_ => Dispatcher.UIThread.Post(() =>
            {
                if (operationToken.IsCancellationRequested || !IsVisible || !IsActive || ViewModel?.Setup is not
                    { IsOpen: true, IsWorkspaceStep: true }) return;

                var target = this.FindControl<Button>("SetupChooseWorkspaceButton");
                if (target?.IsVisible == true && target.IsEnabled)
                    target.Focus(NavigationMethod.Tab, KeyModifiers.None);
            }, DispatcherPriority.Input));
    }

    private async Task<string?> AwaitSourcePickerAndRestoreFocusAsync(
        FolderPickerOperation picker, CancellationToken operationToken)
    {
        try
        {
            // Keep the native picker slot alive until its dialog actually closes, even if its caller is cancelled.
            return await picker.AwaitSelectionAsync(CancellationToken.None, CancellationToken.None);
        }
        finally
        {
            if (!operationToken.IsCancellationRequested)
                RestoreSetupSourceFocusAfterImportCompletes(operationToken);
        }
    }

    private void RestoreSetupSourceFocusAfterImportCompletes(CancellationToken operationToken)
    {
        var command = ViewModel?.Sources.ImportSourceCommand;
        if (command is null) return;

        command.IsExecuting
            .Where(isExecuting => !isExecuting)
            .Take(1)
            .Subscribe(_ =>
            {
                if (operationToken.IsCancellationRequested) return;

                void FocusImportButton()
                {
                    if (operationToken.IsCancellationRequested || !IsVisible || ViewModel?.Setup is not
                        { IsOpen: true, IsSourceStep: true }) return;

                    var target = this.FindControl<Button>("SetupImportSourceButton");
                    if (target?.IsVisible == true && target.IsEnabled)
                        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
                }

                if (Dispatcher.UIThread.CheckAccess()) FocusImportButton();
                else Dispatcher.UIThread.Post(FocusImportButton, DispatcherPriority.Input);
            });
    }

    private void ApplyThemeMode(DesktopThemeMode mode) => RequestedThemeVariant = mode switch
    {
        DesktopThemeMode.System => ThemeVariant.Default,
        DesktopThemeMode.Light => ThemeVariant.Light,
        DesktopThemeMode.Dark => ThemeVariant.Dark,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown desktop theme mode.")
    };

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!TryAdmitEditorShutdown()) { args.Cancel = true; return; }
        if (ViewModel?.CanLeavePanels == false) { args.Cancel = true; return; }
        if (ViewModel is not null) ViewModel.IsLocalProviderPanelOpen = false;
        if (ViewModel is not null) ViewModel.IsNotesPanelOpen = false;
        ViewModel?.Chat?.ClosePanel();
        if (ViewModel is not null) { ViewModel.Research = null; ViewModel.Learning = null; }
        ViewModel?.LocalProviders?.CancelPendingOperation();
        if (_closeApproved) return;
        if (CloseRequested is null)
        {
            // Headless view fixtures have no application lifetime to coordinate. Production App wires this
            // adapter before showing the window and owns the asynchronous shutdown sequence.
            ViewModel!.Operations.Deactivate();
            return;
        }

        args.Cancel = true;
        try { CloseRequested.Invoke(); }
        catch (Exception error)
        {
            Trace.TraceError("A window-close observer failed; the close remains cancelled ({0}).", error.GetType().Name);
        }
        finally { args.Cancel = true; }
    }

    // Before any panel teardown, owner retirement or final App shutdown, an existing draft must be consciously closed.
    // The modal dialog alone does not guard application-wide shutdown (e.g. macOS Cmd+Q).
    internal bool TryAdmitEditorShutdown()
    {
        if (ViewModel?.Document.HasEditorDraft != true) return true;
        Dispatcher.UIThread.Post(() =>
        {
            if (ViewModel?.Document.HasEditorDraft != true) return;
            if (OwnedWindows.OfType<MarkdownDraftDialog>().FirstOrDefault(w => w.IsVisible) is { } dialog)
                dialog.RequestCloseDecision();
            else if (this.FindControl<DocumentView>("DocumentView") is { } view)
                _ = view.OpenMarkdownDraftAsync();
        }, DispatcherPriority.Background);
        return false;
    }

    internal void ApproveClose() => _closeApproved = true;

    internal void ClearCloseApproval() => _closeApproved = false;

    internal void SetShutdownStatus(string? message)
    {
        TextBlock? status;
        try { status = this.FindControl<TextBlock>("ShutdownStatus"); }
        catch (Exception error)
        {
            Trace.TraceError("The shutdown-status control could not be resolved ({0}).", error.GetType().Name);
            return;
        }
        if (status is null) return;

        try { status.Text = message; }
        catch (Exception error)
        {
            Trace.TraceError("A shutdown-status observer failed while updating text ({0}).", error.GetType().Name);
        }

        try { status.IsVisible = !string.IsNullOrEmpty(message); }
        catch (Exception error)
        {
            Trace.TraceError("A shutdown-status observer failed while updating visibility ({0}).", error.GetType().Name);
        }
    }
}
