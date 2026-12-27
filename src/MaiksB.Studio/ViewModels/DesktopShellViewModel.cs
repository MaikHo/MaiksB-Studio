using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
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
    private ResearchExperimentsViewModel? _research;
    private LearningPathsViewModel? _learning;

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

        var chatBusy = Chat is null ? Observable.Return(false) :
            Chat.WhenAnyValue(panel => panel.IsStorageOperationPending);
        var researchBusy = this.WhenAnyValue(shell => shell.Research)
            .Select(editor => editor is null ? Observable.Return(false) : editor.WhenAnyValue(vm => vm.IsBusy))
            .Switch();
        var learningBusy = this.WhenAnyValue(shell => shell.Learning)
            .Select(editor => editor is null ? Observable.Return(false) : editor.WhenAnyValue(vm => vm.IsBusy))
            .Switch();
        var canLeaveTransientPanels = chatBusy.CombineLatest(researchBusy, learningBusy,
            (chatPending, researchPending, learningPending) => !chatPending && !researchPending && !learningPending);
        Setup = new WorkspaceSetupViewModel(Workspace, () =>
        {
            if (!CanLeaveTransientPanels) return false;
            IsLocalProviderPanelOpen = false;
            IsNotesPanelOpen = false;
            Chat?.ClosePanel();
            Research = null;
            Learning = null;
            return true;
        }, canLeaveTransientPanels);
        var canLeavePanels = canLeaveTransientPanels.CombineLatest(
            this.WhenAnyValue(shell => shell.Setup.IsClosed),
            (canLeave, setupIsClosed) => canLeave && setupIsClosed);

        ToggleChatCommand = ReactiveCommand.Create(() =>
        {
            if (!CanLeavePanels || Chat is null) return;
            if (Chat.IsEnabled) Chat.ClosePanel();
            else
            {
                Research = null;
                Learning = null;
                IsNotesPanelOpen = false;
                IsLocalProviderPanelOpen = false;
                Chat.IsEnabled = true;
            }
        }, canLeavePanels);
        ToggleResearchCommand = ReactiveCommand.Create(() =>
        {
            if (!CanLeavePanels) return;
            if (Research is not null) Research = null;
            else if (CurrentResearch is { } capability)
            {
                Chat?.ClosePanel();
                Learning = null;
                IsNotesPanelOpen = false;
                IsLocalProviderPanelOpen = false;
                Research = new ResearchExperimentsViewModel(capability.Id, capability.Store, Workspace.Language)
                {
                    WindowOperations = Operations
                };
            }
        }, this.WhenAnyValue(shell => shell.HasResearch).CombineLatest(canLeavePanels,
            (hasResearch, canLeave) => hasResearch && canLeave));
        ToggleLearningCommand = ReactiveCommand.Create(() =>
        {
            if (!CanLeavePanels) return;
            if (Learning is not null) Learning = null;
            else if (CurrentLearning is { } capability)
            {
                Chat?.ClosePanel();
                Research = null;
                IsNotesPanelOpen = false;
                IsLocalProviderPanelOpen = false;
                Learning = new LearningPathsViewModel(capability.Id, capability.Paths, Workspace.Language,
                    lessonStore: capability.Session as IWorkspaceLearningLessonStore,
                    exerciseStore: capability.Session as IWorkspaceLearningExerciseStore,
                    flashcardStore: capability.Session as IWorkspaceLearningFlashcardStore,
                    attemptStore: capability.Session as IWorkspaceLearningExerciseAttemptStore,
                    referenceStore: capability.Session as IWorkspaceLearningSourceReferenceStore,
                    fileExportStore: capability.Session as IWorkspaceLearningPathFileExportStore)
                {
                    WindowOperations = Operations
                };
            }
        }, this.WhenAnyValue(shell => shell.HasLearning).CombineLatest(canLeavePanels,
            (hasLearning, canLeave) => hasLearning && canLeave));
        ToggleLocalProviderPanelCommand = ReactiveCommand.Create(() =>
        {
            if (CanLeavePanels) IsLocalProviderPanelOpen = !IsLocalProviderPanelOpen;
        }, canLeavePanels);
        ToggleNotesPanelCommand = ReactiveCommand.Create(() =>
        {
            if (CanLeavePanels) IsNotesPanelOpen = !IsNotesPanelOpen;
        }, canLeavePanels);
    }

    /// <summary>Window-local transient chat, when composed.</summary>
    public LocalChatPanelViewModel? Chat { get; }
    /// <summary>Active experiment editor for this workspace only.</summary>
    public ResearchExperimentsViewModel? Research
    {
        get => _research;
        internal set
        {
            if (ReferenceEquals(_research, value)) return;
            this.RaiseAndSetIfChanged(ref _research, value);
            this.RaisePropertyChanged(nameof(IsResearchOpen));
            this.RaisePropertyChanged(nameof(IsDocumentOpen));
        }
    }

    internal bool CanLeaveChat => Chat?.IsStorageOperationPending != true;
    internal bool CanLeaveResearch => Research?.HasPendingOperation != true;
    internal bool CanLeaveTransientPanels => CanLeaveChat && CanLeaveResearch && Learning?.HasPendingOperation != true;
    internal bool CanLeavePanels => CanLeaveTransientPanels && Setup.IsClosed;

    /// <summary>Active learning editor bound to the current workspace.</summary>
    public LearningPathsViewModel? Learning
    {
        get => _learning;
        internal set
        {
            if (ReferenceEquals(_learning, value)) return;
            this.RaiseAndSetIfChanged(ref _learning, value);
            this.RaisePropertyChanged(nameof(IsLearningOpen));
            this.RaisePropertyChanged(nameof(IsDocumentOpen));
        }
    }

    /// <summary>Localized entry for the offline learning area.</summary>
    public string LearningLabel => LearningPathsCopy.For(Workspace.Language).Heading;
    /// <summary>Only a matching workspace capability enables the entry.</summary>
    public bool HasLearning => CurrentLearning is not null;
    /// <summary>Whether learning occupies the document area.</summary>
    public bool IsLearningOpen => Learning is not null;
    /// <summary>Whether neither standalone editor occupies the document area.</summary>
    public bool IsDocumentOpen => !IsResearchOpen && !IsLearningOpen;

    private (WorkspaceId Id, IWorkspaceLearningPathStore Paths, IWorkspaceSession Session)? CurrentLearning
    {
        get
        {
            var session = Presentation.CaptureOwner().Session;
            return session is IWorkspaceLearningPathStore paths &&
                WorkspaceId.TryParse(session.Id, out var id) &&
                string.Equals(id.Value, paths.WorkspaceId, StringComparison.Ordinal)
                ? (id, paths, session) : null;
        }
    }

    /// <summary>Opens or detaches the current workspace's learning editor.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLearningCommand { get; }


    /// <summary>Localized entry in the window footer.</summary>
    public string ResearchLabel => ResearchExperimentsCopy.For(Workspace.Language).Heading;
    /// <summary>Only sessions with a matching research capability can open the editor.</summary>
    public bool HasResearch => CurrentResearch is not null;
    /// <summary>Whether the research panel replaces the document area.</summary>
    public bool IsResearchOpen => Research is not null;

    private (WorkspaceId Id, IWorkspaceResearchExperimentStore Store)? CurrentResearch
    {
        get
        {
            var session = Presentation.CaptureOwner().Session;
            return session is IWorkspaceResearchExperimentStore store &&
                WorkspaceId.TryParse(session.Id, out var id) &&
                string.Equals(id.Value, store.WorkspaceId, StringComparison.Ordinal)
                ? (id, store) : null;
        }
    }

    /// <summary>Opens or clears the chat without contacting a provider.</summary>
    public ReactiveCommand<Unit, Unit> ToggleChatCommand { get; }
    /// <summary>Opens or detaches the workspace editor.</summary>
    public ReactiveCommand<Unit, Unit> ToggleResearchCommand { get; }

    internal void ApplyResearchWorkspace()
    {
        Research = null;
        Learning = null;
        this.RaisePropertyChanged(nameof(HasResearch));
        this.RaisePropertyChanged(nameof(HasLearning));
    }

    internal void ApplyResearchLanguage(UiLanguage language)
    {
        this.RaisePropertyChanged(nameof(ResearchLabel));
        this.RaisePropertyChanged(nameof(NotesLabel));
        if (Research is not null) Research.Language = language;
        this.RaisePropertyChanged(nameof(LearningLabel));
        if (Learning is not null) Learning.Language = language;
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
    /// <summary>Workspace-bound notes feature explicitly composed by the production desktop root.</summary>
    public NotesViewModel? Notes { get; }
    /// <summary>Explicit workspace setup presentation over existing workspace and source commands.</summary>
    public WorkspaceSetupViewModel Setup { get; }
    /// <summary>Whether the composed local-provider panel can be opened from the shell.</summary>
    public bool HasLocalProviders => LocalProviders is not null;
    /// <summary>Whether the composed notes feature can be opened from the shell.</summary>
    public bool HasNotes => Notes is not null;
    /// <summary>Localized shell entry, even while the notes panel itself is inactive.</summary>
    public string NotesLabel => NotesCopy.For(Workspace.Language).Heading;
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
            if (_isLocalProviderPanelOpen == value || (value && !CanLeavePanels)) return;
            this.RaiseAndSetIfChanged(ref _isLocalProviderPanelOpen, value);
            if (value) { Chat?.ClosePanel(); Research = null; Learning = null; IsNotesPanelOpen = false; }
            else LocalProviders?.CancelPendingOperation();
        }
    }

    /// <summary>Controls visibility of the workspace notes panel.</summary>
    public bool IsNotesPanelOpen
    {
        get => _isNotesPanelOpen;
        set
        {
            if (_isNotesPanelOpen == value || (value && !CanLeavePanels)) return;
            this.RaiseAndSetIfChanged(ref _isNotesPanelOpen, value);
            if (value) { Chat?.ClosePanel(); Research = null; Learning = null; IsLocalProviderPanelOpen = false; }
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
