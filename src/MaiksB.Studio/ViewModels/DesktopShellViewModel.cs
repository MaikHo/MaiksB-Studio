using ReactiveUI;
using System.Reactive;

namespace MaiksB.Studio.ViewModels;

/// <summary>Composition root exposed to the window; feature state remains owned by its specialized module.</summary>
public sealed class DesktopShellViewModel : ReactiveObject
{
    private DesktopThemeMode _themeMode = DesktopThemeMode.System;
    private bool _isLocalProviderPanelOpen;

    /// <summary>Composes the feature modules used by the desktop shell.</summary>
    public DesktopShellViewModel(WorkspaceViewModel workspace, SearchViewModel search,
        SourceManagerViewModel sources, DocumentViewModel document, BookmarkViewModel? bookmarks = null,
        LocalModelProviderViewModel? localProviders = null)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        Search = search ?? throw new ArgumentNullException(nameof(search));
        Sources = sources ?? throw new ArgumentNullException(nameof(sources));
        Document = document ?? throw new ArgumentNullException(nameof(document));
        Bookmarks = bookmarks;
        LocalProviders = localProviders;
        Setup = new WorkspaceSetupViewModel(Workspace, () => IsLocalProviderPanelOpen = false);
        ToggleLocalProviderPanelCommand = ReactiveCommand.Create(
            () => { IsLocalProviderPanelOpen = !IsLocalProviderPanelOpen; },
            this.WhenAnyValue(shell => shell.Setup.IsClosed, shell => shell.HasLocalProviders,
                (isClosed, hasProviders) => isClosed && hasProviders));
    }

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

    /// <summary>Whether the composed local-provider panel can be opened from the shell.</summary>
    public bool HasLocalProviders => LocalProviders is not null;

    /// <summary>Explicitly opens or closes the local-provider panel without starting a provider request.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLocalProviderPanelCommand { get; }

    /// <summary>Controls visibility of the local-provider panel.</summary>
    public bool IsLocalProviderPanelOpen
    {
        get => _isLocalProviderPanelOpen;
        set
        {
            if (_isLocalProviderPanelOpen == value) return;
            this.RaiseAndSetIfChanged(ref _isLocalProviderPanelOpen, value);
            if (!value) LocalProviders?.CancelPendingOperation();
        }
    }

    /// <summary>Explicit two-step workspace setup using the existing workspace and source commands.</summary>
    public WorkspaceSetupViewModel Setup { get; }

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
