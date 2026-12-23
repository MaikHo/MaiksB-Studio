using ReactiveUI;
using System.Reactive;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

/// <summary>Composition root exposed to the window; feature state remains owned by its specialized module.</summary>
public sealed class DesktopShellViewModel : ReactiveObject
{
    private DesktopThemeMode _themeMode = DesktopThemeMode.System;
    private bool _isLocalProviderPanelOpen;
    private bool _isNotesPanelOpen;

    /// <summary>Composes the feature modules used by the desktop shell.</summary>
    public DesktopShellViewModel(WorkspaceViewModel workspace, SearchViewModel search,
        SourceManagerViewModel sources, DocumentViewModel document, BookmarkViewModel? bookmarks = null,
        LocalModelProviderViewModel? localProviders = null, NotesViewModel? notes = null, LocalChatPanelViewModel? chat = null)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        Search = search ?? throw new ArgumentNullException(nameof(search));
        Sources = sources ?? throw new ArgumentNullException(nameof(sources));
        Document = document ?? throw new ArgumentNullException(nameof(document));
        Bookmarks = bookmarks;
        LocalProviders = localProviders;
        Notes = notes;
        Chat = chat;
        var canLeaveChat = Chat is null ? Observable.Return(true) :
            Chat.WhenAnyValue(x => x.IsStorageOperationPending).Select(pending => !pending);
        ToggleChatCommand = ReactiveCommand.Create(() =>
        {
            if (Chat is null || !CanLeaveChat) return;
            if (Chat.IsEnabled) Chat.ClosePanel();
            else
            {
                IsNotesPanelOpen = false;
                IsLocalProviderPanelOpen = false;
                Chat.IsEnabled = true;
            }
        }, canLeaveChat);
        ToggleLocalProviderPanelCommand = ReactiveCommand.Create(() =>
        {
            if (CanLeaveChat) IsLocalProviderPanelOpen = !IsLocalProviderPanelOpen;
        }, canLeaveChat);
        ToggleNotesPanelCommand = ReactiveCommand.Create(() =>
        {
            if (CanLeaveChat) IsNotesPanelOpen = !IsNotesPanelOpen;
        }, canLeaveChat);
    }

    /// <summary>Window-local transient chat, when composed.</summary>
    public LocalChatPanelViewModel? Chat { get; }

    internal bool CanLeaveChat => Chat?.IsStorageOperationPending != true;

    /// <summary>Opens or clears the chat without contacting a provider.</summary>
    public ReactiveCommand<Unit, Unit> ToggleChatCommand { get; }

    /// <summary>Workspace module composed into the shell.</summary>
    public WorkspaceViewModel Workspace { get; }
    /// <summary>Search module composed into the shell.</summary>
    public SearchViewModel Search { get; }
    /// <summary>Source manager module composed into the shell.</summary>
    public SourceManagerViewModel Sources { get; }
    /// <summary>Document module composed into the shell.</summary>
    public DocumentViewModel Document { get; }
    /// <summary>Workspace bookmark feature composed into the desktop shell.</summary>
    public BookmarkViewModel? Bookmarks { get; }

    /// <summary>Optional local-provider feature explicitly composed by the production desktop root.</summary>
    public LocalModelProviderViewModel? LocalProviders { get; }

    /// <summary>Workspace-bound notes feature explicitly composed by the production desktop root.</summary>
    public NotesViewModel? Notes { get; }

    /// <summary>Whether the composed local-provider panel can be opened from the shell.</summary>
    public bool HasLocalProviders => LocalProviders is not null;

    /// <summary>Whether the composed notes feature can be opened from the shell.</summary>
    public bool HasNotes => Notes is not null;

    /// <summary>Explicitly opens or closes the local-provider panel without starting a provider request.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLocalProviderPanelCommand { get; }

    /// <summary>Explicitly opens or closes the workspace notes panel.</summary>
    public ReactiveCommand<Unit, Unit> ToggleNotesPanelCommand { get; }

    /// <summary>Controls visibility of the local-provider panel.</summary>
    public bool IsLocalProviderPanelOpen
    {
        get => _isLocalProviderPanelOpen;
        set
        {
            if (_isLocalProviderPanelOpen == value || (value && !CanLeaveChat)) return;
            this.RaiseAndSetIfChanged(ref _isLocalProviderPanelOpen, value);
            if (value) { Chat?.ClosePanel(); IsNotesPanelOpen = false; }
            else LocalProviders?.CancelPendingOperation();
        }
    }

    /// <summary>Controls visibility of the workspace notes panel.</summary>
    public bool IsNotesPanelOpen
    {
        get => _isNotesPanelOpen;
        set
        {
            if (_isNotesPanelOpen == value || (value && !CanLeaveChat)) return;
            this.RaiseAndSetIfChanged(ref _isNotesPanelOpen, value);
            if (value) { Chat?.ClosePanel(); IsLocalProviderPanelOpen = false; }
        }
    }

    /// <summary>Window-local appearance choice; System is the default on every application launch.</summary>
    public DesktopThemeMode ThemeMode
    {
        get => _themeMode;
        set
        {
            if (_themeMode == value) return;
            this.RaiseAndSetIfChanged(ref _themeMode, value);
            this.RaisePropertyChanged(nameof(SelectedThemeIndex));
        }
    }

    /// <summary>Native selector index projected from the selected appearance mode.</summary>
    public int SelectedThemeIndex
    {
        get => (int)ThemeMode;
        set
        {
            if (Enum.IsDefined(typeof(DesktopThemeMode), value)) ThemeMode = (DesktopThemeMode)value;
        }
    }

    /// <summary>The same window lifecycle instance shared by all feature modules.</summary>
    public WorkspaceOperationLifecycle Operations => Workspace.Operations;

    /// <summary>The existing workspace owner used at the window activation boundary.</summary>
    internal WorkspacePresentationContext Presentation => Workspace.Presentation;
}

/// <summary>Appearance mode applied to the current desktop window.</summary>
public enum DesktopThemeMode
{
    /// <summary>Follow the operating system or inherited Avalonia theme.</summary>
    System,
    /// <summary>Use the light Fluent theme.</summary>
    Light,
    /// <summary>Use the dark Fluent theme.</summary>
    Dark
}
