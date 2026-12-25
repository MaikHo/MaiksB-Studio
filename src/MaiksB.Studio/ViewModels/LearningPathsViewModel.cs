using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Manages paths through one explicitly captured workspace and its matching capability.</summary>
public sealed partial class LearningPathsViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly WorkspaceId _workspaceId;
    private readonly IWorkspaceLearningPathStore _store;
    private readonly IWorkspaceLearningLessonStore? _lessonStore;
    private readonly IWorkspaceLearningExerciseStore? _exerciseStore;
    private readonly IWorkspaceLearningFlashcardStore? _flashcardStore;
    private readonly LearningPathOperations _operations;
    private readonly LearningLessonOperations _lessonOperations;
    private readonly LearningExerciseOperations _exerciseOperations;
    private readonly LearningFlashcardOperations _flashcardOperations;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private IUiDispatcher? _uiDispatcher;
    private UiLanguage _language;
    private WorkspaceLearningPath? _selectedPath;
    private WorkspaceLearningLesson? _selectedLesson;
    private string _lessonTitle = string.Empty;
    private string _lessonText = string.Empty;
    private string _selectedLessonTitle = string.Empty;
    private string _lessonRenameStatus = string.Empty;
    private string _selectedLessonText = string.Empty;
    private string _lessonTextSaveStatus = string.Empty;
    private string _lessonCompletionStatus = string.Empty;
    private string _exercisePrompt = string.Empty;
    private string _exerciseHint = string.Empty;
    private string _exerciseStatus = string.Empty;
    private string _flashcardFront = string.Empty;
    private string _flashcardBack = string.Empty;
    private string _flashcardStatus = string.Empty;
    private bool _flashcardDraftTouched;
    private WorkspaceLearningExercise? _selectedExercise;
    private LearningExerciseEditBaseline? _exerciseEditBaseline;
    private string _exerciseEditPrompt = string.Empty;
    private string _exerciseEditHint = string.Empty;
    private string _exerciseEditStatus = string.Empty;
    // Conflicts are tracked per row for this workspace-bound view model. A conflict on
    // another exercise must not replace an unresolved lock established earlier.
    private readonly HashSet<(string LessonId, string ExerciseId)> _exerciseEditConflicts = [];
    private string? _replacingSelectedExerciseId;
    private bool _exerciseDraftTouched;
    private string? _replacingSelectedLessonId;
    private LearningLessonsPresentationState _lessonStatus = LearningLessonsPresentationState.Unavailable;
    private bool _lessonListLoaded;
    private string _name = string.Empty;
    private LearningPathsPresentationState _status = LearningPathsPresentationState.Loading;
    private bool _isActive;
    private bool _isBusy;
    private int _activation;
    private int _lessonSelection;
    private int _lessonCreateInFlight;
    private int _lessonRenameInFlight;
    private int _lessonTextSaveInFlight;
    private int _lessonEditorGeneration;
    private int _lessonTextEditorGeneration;
    private int _lessonTargetSelection;
    private int _lessonCompletionInFlight;
    private int _exerciseSelection;
    private int _flashcardSelection;
    private int _flashcardDraftGeneration;
    private int _flashcardCreateInFlight;
    private int _exerciseEditSelection;
    private int _exerciseDraftGeneration;
    private int _exerciseCreateInFlight;
    private int _exerciseEditInFlight;
    private int _exerciseEditGeneration;
    private bool _exerciseRefreshPending;
    // Collapses any number of path changes while the serial operation gate is occupied into one current-path refresh.
    private bool _lessonRefreshPending;

    /// <summary>Creates a panel bound to the supplied workspace identity and workspace-bound store.</summary>
    public LearningPathsViewModel(WorkspaceId workspaceId, IWorkspaceLearningPathStore store,
        UiLanguage language = UiLanguage.Deutsch, LearningPathOperations? operations = null,
        IWorkspaceLearningLessonStore? lessonStore = null, LearningLessonOperations? lessonOperations = null,
        IWorkspaceLearningExerciseStore? exerciseStore = null, LearningExerciseOperations? exerciseOperations = null,
        IWorkspaceLearningFlashcardStore? flashcardStore = null, LearningFlashcardOperations? flashcardOperations = null,
        IWorkspaceLearningExerciseAttemptStore? attemptStore = null, IWorkspaceLearningSourceReferenceStore? referenceStore = null,
        IWorkspaceLearningPathFileExportStore? fileExportStore = null)
    {
        if (string.IsNullOrWhiteSpace(workspaceId.Value)) throw new ArgumentException("A workspace identity is required.", nameof(workspaceId));
        _workspaceId = workspaceId;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _lessonStore = lessonStore;
        _operations = operations ?? new LearningPathOperations();
        _lessonOperations = lessonOperations ?? new LearningLessonOperations();
        _exerciseStore = exerciseStore;
        _exerciseOperations = exerciseOperations ?? new LearningExerciseOperations();
        _flashcardStore = flashcardStore;
        _flashcardOperations = flashcardOperations ?? new LearningFlashcardOperations();
        _language = language;
        _attemptStore = attemptStore;
        _referenceStore = referenceStore;
        _fileExportStore = fileExportStore;
        InitializeFileExportCommand();
        InitializeAttemptCommands();
        InitializeReferenceCommands();
        SetExerciseStatus(_exerciseStore is null ? Copy.ExercisesUnavailable : Copy.ExercisesInactive);
        SetFlashcardStatus(_flashcardStore is null || !CanUseFlashcards ? Copy.FlashcardsUnavailable : Copy.FlashcardsInactive);
        RefreshCommand = ReactiveCommand.CreateFromTask(RunRefreshAsync, this.WhenAnyValue(owner => owner.CanRefresh));
        CreateCommand = ReactiveCommand.CreateFromTask(RunCreateAsync, this.WhenAnyValue(owner => owner.CanCreate));
        RenameCommand = ReactiveCommand.CreateFromTask(RunRenameAsync, this.WhenAnyValue(owner => owner.CanRename));
        RefreshLessonsCommand = ReactiveCommand.CreateFromTask(RunRefreshLessonsAsync, this.WhenAnyValue(owner => owner.CanRefreshLessons));
        CreateLessonCommand = ReactiveCommand.CreateFromTask(RunCreateLessonAsync, this.WhenAnyValue(owner => owner.CanCreateLesson));
        RenameLessonCommand = ReactiveCommand.CreateFromTask(RunRenameLessonAsync, this.WhenAnyValue(owner => owner.CanRenameLesson));
        SaveLessonTextCommand = ReactiveCommand.CreateFromTask(RunSaveLessonTextAsync, this.WhenAnyValue(owner => owner.CanSaveSelectedLessonText));
        SetLessonCompletionCommand = ReactiveCommand.CreateFromTask(RunSetLessonCompletionAsync,
            this.WhenAnyValue(owner => owner.CanSetLessonCompletion));
        RefreshExercisesCommand = ReactiveCommand.CreateFromTask(RunRefreshExercisesAsync,
            this.WhenAnyValue(owner => owner.CanRefreshExercises));
        CreateExerciseCommand = ReactiveCommand.CreateFromTask(RunCreateExerciseAsync,
            this.WhenAnyValue(owner => owner.CanCreateExercise));
        RefreshFlashcardsCommand = ReactiveCommand.CreateFromTask(RunRefreshFlashcardsAsync,
            this.WhenAnyValue(owner => owner.CanRefreshFlashcards));
        CreateFlashcardCommand = ReactiveCommand.CreateFromTask(RunCreateFlashcardAsync,
            this.WhenAnyValue(owner => owner.CanCreateFlashcard));
        SaveFlashcardEditCommand = ReactiveCommand.CreateFromTask(RunSaveFlashcardEditAsync,
            this.WhenAnyValue(owner => owner.CanSaveFlashcardEdit));
        SaveExerciseEditCommand = ReactiveCommand.CreateFromTask(RunSaveExerciseEditAsync,
            this.WhenAnyValue(owner => owner.CanSaveExerciseEdit));

        this.WhenActivated(disposables =>
        {
            _isActive = true;
            this.RaisePropertyChanged(nameof(IsActive));
            this.RaisePropertyChanged(nameof(CanCreate));
            this.RaisePropertyChanged(nameof(CanRefresh));
            this.RaisePropertyChanged(nameof(CanRename));
            this.RaisePropertyChanged(nameof(CanRefreshLessons));
            this.RaisePropertyChanged(nameof(CanCreateLesson));
            this.RaisePropertyChanged(nameof(CanEditSelectedLessonTitle));
            this.RaisePropertyChanged(nameof(CanRenameLesson));
            this.RaisePropertyChanged(nameof(CanEditSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
            this.RaisePropertyChanged(nameof(CanRefreshExercises));
            this.RaisePropertyChanged(nameof(CanEditExerciseDraft));
            this.RaisePropertyChanged(nameof(CanCreateExercise));
            this.RaisePropertyChanged(nameof(CanEditSelectedExercise));
            this.RaisePropertyChanged(nameof(CanSaveExerciseEdit));
            this.RaisePropertyChanged(nameof(CanRefreshFlashcards));
            this.RaisePropertyChanged(nameof(CanEditFlashcardDraft));
            this.RaisePropertyChanged(nameof(CanCreateFlashcard));
            RaiseFlashcardEditCanExecute();
            RaiseAttemptCanExecute();
            var activation = Interlocked.Increment(ref _activation);
            SetStatus(LearningPathsPresentationState.Loading);
            ClearLessonSelection();
            var lifetime = new CancellationTokenSource();
            Disposable.Create(() =>
            {
                _isActive = false;
                ResetReferences();
                InvalidateFileExport();
                Interlocked.Increment(ref _activation);
                Interlocked.Increment(ref _lessonSelection);
                Interlocked.Increment(ref _exerciseSelection);
                _lessonRefreshPending = false;
                _exerciseRefreshPending = false;
                ClearLessonSelection();
                ClearExercises();
                Interlocked.Increment(ref _flashcardSelection);
                ClearFlashcards();
                SetLessonStatus(_lessonStore is null ? LearningLessonsPresentationState.Unavailable : LearningLessonsPresentationState.Inactive);
                SetBusy(false);
                lifetime.Cancel();
                lifetime.Dispose();
                this.RaisePropertyChanged(nameof(IsActive));
                this.RaisePropertyChanged(nameof(CanCreate));
                this.RaisePropertyChanged(nameof(CanRefresh));
                this.RaisePropertyChanged(nameof(CanRename));
                this.RaisePropertyChanged(nameof(CanRefreshLessons));
                this.RaisePropertyChanged(nameof(CanCreateLesson));
                this.RaisePropertyChanged(nameof(CanEditSelectedLessonTitle));
                this.RaisePropertyChanged(nameof(CanRenameLesson));
                this.RaisePropertyChanged(nameof(CanEditSelectedLessonText));
                this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
                this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
                this.RaisePropertyChanged(nameof(CanRefreshExercises));
                this.RaisePropertyChanged(nameof(CanEditExerciseDraft));
                this.RaisePropertyChanged(nameof(CanCreateExercise));
                this.RaisePropertyChanged(nameof(CanEditSelectedExercise));
                this.RaisePropertyChanged(nameof(CanSaveExerciseEdit));
                this.RaisePropertyChanged(nameof(CanRefreshFlashcards));
                this.RaisePropertyChanged(nameof(CanEditFlashcardDraft));
                this.RaisePropertyChanged(nameof(CanCreateFlashcard));
                RaiseFlashcardEditCanExecute();
                RaiseAttemptCanExecute();
            }).DisposeWith(disposables);

            // Each invocation is linked to this activation; deactivation cancels work and the generation guard
            // prevents adapters that complete despite cancellation from publishing stale UI state.
            // Command exceptions are handled at their call sites so a later activation cannot misattribute them.
            ActiveToken = lifetime.Token;
            if (WindowOperations is { } exportOperations)
                exportOperations.WhenAnyValue(vm => vm.IsBusy).Subscribe(_ => RaiseExportProperties()).DisposeWith(disposables);
            RaiseExportProperties();
            this.WhenAnyValue(vm => vm.SelectedPath, vm => vm.SelectedLesson, vm => vm.SelectedExercise,
                    vm => vm.SelectedFlashcard, vm => vm.IsBusy)
                .Subscribe(_ => OnReferenceSelectionChanged()).DisposeWith(disposables);
            if (IsBusy)
            {
                this.WhenAnyValue(owner => owner.IsBusy)
                    .Where(isBusy => !isBusy)
                    .Take(1)
                    .Subscribe(_ => RefreshCommand.Execute(Unit.Default).Subscribe())
                    .DisposeWith(disposables);
            }
            else
            {
                RefreshCommand.Execute(Unit.Default).Subscribe().DisposeWith(disposables);
            }
        });
    }

    private CancellationToken ActiveToken { get; set; }
    /// <summary>ReactiveUI activation boundary owned by the view.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>Paths read from the captured workspace.</summary>
    public ObservableCollection<WorkspaceLearningPath> Paths { get; } = [];
    /// <summary>Lessons belonging to the explicitly selected learning path.</summary>
    public ObservableCollection<WorkspaceLearningLesson> Lessons { get; } = [];
    /// <summary>Exercises loaded for only the current saved lesson.</summary>
    public ObservableCollection<WorkspaceLearningExercise> Exercises { get; } = [];
    /// <summary>Reloads the bound workspace path list.</summary>
    public ReactiveCommand<Unit, LearningPathListResult> RefreshCommand { get; }
    /// <summary>Creates a path using the current name field.</summary>
    public ReactiveCommand<Unit, LearningPathWriteResult> CreateCommand { get; }
    /// <summary>Renames the selected path using the current name field.</summary>
    public ReactiveCommand<Unit, LearningPathWriteResult> RenameCommand { get; }
    /// <summary>Reads lessons for the explicitly selected path.</summary>
    public ReactiveCommand<Unit, LearningLessonListResult> RefreshLessonsCommand { get; }
    /// <summary>Creates a lesson only after the user activates the separate create action.</summary>
    public ReactiveCommand<Unit, LearningLessonWriteResult> CreateLessonCommand { get; }
    /// <summary>Renames only the explicitly selected lesson with the separate title editor.</summary>
    public ReactiveCommand<Unit, LearningLessonWriteResult> RenameLessonCommand { get; }
    /// <summary>Saves text only for the explicitly selected lesson after a separate user action.</summary>
    public ReactiveCommand<Unit, LearningLessonWriteResult> SaveLessonTextCommand { get; }
    /// <summary>Changes completion only for the explicitly selected lesson after a separate user action.</summary>
    public ReactiveCommand<Unit, LearningLessonWriteResult> SetLessonCompletionCommand { get; }
    /// <summary>Reads exercises through the separately supplied workspace capability for the selected lesson.</summary>
    public ReactiveCommand<Unit, LearningExerciseListResult> RefreshExercisesCommand { get; }
    /// <summary>Creates one exercise only after the user activates the separate create action.</summary>
    public ReactiveCommand<Unit, LearningExerciseWriteResult> CreateExerciseCommand { get; }
    /// <summary>Reads manually authored cards for the selected lesson.</summary>
    public ReactiveCommand<Unit, LearningFlashcardListResult> RefreshFlashcardsCommand { get; }
    /// <summary>Creates one manually authored card after explicit activation.</summary>
    public ReactiveCommand<Unit, LearningFlashcardWriteResult> CreateFlashcardCommand { get; }
    /// <summary>Saves prompt and optional hint only for the explicitly selected saved exercise.</summary>
    public ReactiveCommand<Unit, LearningExerciseEditResult> SaveExerciseEditCommand { get; }
    /// <summary>Localized labels and messages for the panel.</summary>
    public LearningPathsCopy Copy => LearningPathsCopy.For(_language);
    /// <summary>Whether the panel's activation is alive.</summary>
    public bool IsActive => _isActive;
    /// <summary>Whether a workspace operation is in progress across all panel commands.</summary>
    public bool IsBusy => _isBusy;
    private int _pendingOperations;
    internal bool HasPendingOperation => Volatile.Read(ref _pendingOperations) != 0;
    internal WorkspaceOperationLifecycle? WindowOperations { get; init; }
    /// <summary>Whether the bound store's workspace matches the explicit identity.</summary>
    public bool CanEdit => string.Equals(_workspaceId.Value, _store.WorkspaceId, StringComparison.Ordinal);
    /// <summary>Whether the active panel can start a workspace operation.</summary>
    public bool CanRefresh => IsActive && !IsBusy;
    /// <summary>Whether the current panel and name allow creating a path.</summary>
    public bool CanCreate => CanRefresh && CanEdit && IsValidName(Name);
    /// <summary>Whether a selected path can be renamed to the current valid name.</summary>
    public bool CanRename => CanCreate && SelectedPath is not null;
    /// <summary>Whether a lesson store is available for the captured workspace.</summary>
    public bool CanUseLessons => _lessonStore is not null && CanEdit &&
        string.Equals(_workspaceId.Value, _lessonStore.WorkspaceId, StringComparison.Ordinal);
    /// <summary>Whether lessons can be refreshed for the selected path.</summary>
    public bool CanRefreshLessons => CanRefresh && CanUseLessons && SelectedPath is not null;
    /// <summary>Whether the selected lesson title can be edited; validity only controls whether it can be saved.</summary>
    public bool CanEditSelectedLessonTitle => CanRefreshLessons && SelectedLesson is not null;
    /// <summary>Whether a valid lesson can be explicitly created for the selected path.</summary>
    public bool CanCreateLesson => CanRefreshLessons && !IsBusy && IsValidLessonTitle(LessonTitle) && LessonText.Length <= WorkspaceLearningLesson.MaximumTextLength;
    /// <summary>Whether an explicitly selected lesson can be renamed to the current valid title.</summary>
    public bool CanRenameLesson => CanEditSelectedLessonTitle && IsValidLessonTitle(SelectedLessonTitle);
    /// <summary>Whether the selected lesson text editor is available for the active workspace.</summary>
    public bool CanEditSelectedLessonText => IsActive && CanUseLessons && SelectedPath is not null && SelectedLesson is not null;
    /// <summary>Whether the current selected-lesson text draft is within the model limit and can be saved.</summary>
    public bool CanSaveSelectedLessonText => CanRefreshLessons && SelectedLesson is not null &&
        SelectedLessonText.Length <= WorkspaceLearningLesson.MaximumTextLength;
    /// <summary>Whether the explicitly selected lesson can have its completion state changed.</summary>
    public bool CanSetLessonCompletion => CanRefreshLessons && SelectedLesson is not null;
    /// <summary>Whether exercise operations are available through the matching workspace capability.</summary>
    public bool CanUseExercises => _exerciseStore is not null && CanUseLessons &&
        string.Equals(_workspaceId.Value, _exerciseStore.WorkspaceId, StringComparison.Ordinal);
    /// <summary>Whether exercises can be refreshed for the selected lesson.</summary>
    public bool CanRefreshExercises => CanRefresh && CanUseExercises && SelectedPath is not null && SelectedLesson is not null;
    /// <summary>Whether exercise draft fields remain usable for the current authorized target.</summary>
    public bool CanEditExerciseDraft => IsActive && CanUseExercises && SelectedPath is not null && SelectedLesson is not null;
    /// <summary>Whether the separate plain-text exercise draft is valid for explicit creation.</summary>
    public bool CanCreateExercise => CanRefreshExercises && IsValidExerciseText(ExercisePrompt, required: true) &&
        IsValidExerciseText(ExerciseHint, required: false);
    /// <summary>Whether the explicitly supplied flashcard capability matches the selected workspace.</summary>
    public bool CanUseFlashcards => _flashcardStore is not null && CanUseLessons &&
        string.Equals(_workspaceId.Value, _flashcardStore.WorkspaceId, StringComparison.Ordinal);
    /// <summary>Whether cards can be loaded for the current lesson.</summary>
    public bool CanRefreshFlashcards => CanRefresh && CanUseFlashcards && SelectedPath is not null && SelectedLesson is not null;
    /// <summary>Whether the card draft is available for the active matching workspace and lesson.</summary>
    public bool CanEditFlashcardDraft => IsActive && CanUseFlashcards && SelectedPath is not null && SelectedLesson is not null;
    /// <summary>Whether the current front/back draft can be explicitly saved.</summary>
    public bool CanCreateFlashcard => CanRefreshFlashcards && IsValidFlashcardSide(FlashcardFront) && IsValidFlashcardSide(FlashcardBack);
    /// <summary>Cards for only the currently selected saved lesson.</summary>
    public ObservableCollection<WorkspaceLearningFlashcard> Flashcards { get; } = [];
    /// <summary>Localized status for the current lesson's cards.</summary>
    public string FlashcardStatus => _flashcardStatus;
    /// <summary>Required user-authored front side; editing never writes.</summary>
    public string FlashcardFront
    {
        get => _flashcardFront;
        set
        {
            if (_flashcardFront == value) return;
            this.RaiseAndSetIfChanged(ref _flashcardFront, value ?? string.Empty);
            Interlocked.Increment(ref _flashcardDraftGeneration);
            _flashcardDraftTouched = true;
            this.RaisePropertyChanged(nameof(CanCreateFlashcard));
            this.RaisePropertyChanged(nameof(CanEditFlashcardDraft));
            this.RaisePropertyChanged(nameof(FlashcardValidationStatus));
        }
    }
    /// <summary>Required user-authored back side; editing never writes.</summary>
    public string FlashcardBack
    {
        get => _flashcardBack;
        set
        {
            if (_flashcardBack == value) return;
            this.RaiseAndSetIfChanged(ref _flashcardBack, value ?? string.Empty);
            Interlocked.Increment(ref _flashcardDraftGeneration);
            _flashcardDraftTouched = true;
            this.RaisePropertyChanged(nameof(CanCreateFlashcard));
            this.RaisePropertyChanged(nameof(FlashcardValidationStatus));
        }
    }
    /// <summary>Shows invalid manually entered card sides after editing.</summary>
    public string FlashcardValidationStatus => _flashcardDraftTouched && CanUseFlashcards && SelectedLesson is not null &&
        (!IsValidFlashcardSide(FlashcardFront) || !IsValidFlashcardSide(FlashcardBack)) ? Copy.InvalidFlashcard : string.Empty;
    /// <summary>Whether a saved exercise can be explicitly selected for editing.</summary>
    public bool CanEditSelectedExercise => IsActive && CanUseExercises && SelectedPath is not null &&
        SelectedLesson is not null && SelectedExercise is not null;
    /// <summary>Whether the selected saved exercise draft passes the same rules as creation.</summary>
    public bool CanSaveExerciseEdit => CanRefresh && CanEditSelectedExercise && _exerciseEditBaseline is not null &&
        SelectedExercise is { } selected && !_exerciseEditConflicts.Contains((selected.LessonId, selected.Id)) &&
        IsValidExerciseText(ExerciseEditPrompt, required: true) && IsValidExerciseText(ExerciseEditHint, required: false);
    /// <summary>The saved row chosen for deliberate editing; selection never writes.</summary>
    public WorkspaceLearningExercise? SelectedExercise
    {
        get => _selectedExercise;
        set
        {
            if (ReferenceEquals(_selectedExercise, value)) return;
            if (_replacingSelectedExerciseId is not null && value is null) return;
            if (_replacingSelectedExerciseId is { } sameExerciseId && value?.Id == sameExerciseId)
            {
                this.RaiseAndSetIfChanged(ref _selectedExercise, value);
                return;
            }
            this.RaiseAndSetIfChanged(ref _selectedExercise, value);
            Interlocked.Increment(ref _exerciseEditSelection);
            Interlocked.Increment(ref _exerciseEditGeneration);
            ClearAttemptSelection();
            if (value is not null && _exerciseEditConflicts.Contains((value.LessonId, value.Id)))
            {
                _exerciseEditBaseline = null;
                ExerciseEditPrompt = string.Empty;
                ExerciseEditHint = string.Empty;
                SetExerciseEditStatus(Copy.ExerciseEditConflict);
                RaiseExerciseEditCanExecute();
                return;
            }
            _exerciseEditBaseline = value is not null && SelectedLesson is not null &&
                string.Equals(value.LessonId, SelectedLesson.Id, StringComparison.Ordinal)
                    ? LearningExerciseEditBaseline.Capture(_workspaceId, value) : null;
            ExerciseEditPrompt = value?.Prompt ?? string.Empty;
            ExerciseEditHint = value?.SolutionHint ?? string.Empty;
            SetExerciseEditStatus(string.Empty);
            RaiseExerciseEditCanExecute();
        }
    }
    /// <summary>Current prompt draft for the selected saved exercise; editing never writes.</summary>
    public string ExerciseEditPrompt
    {
        get => _exerciseEditPrompt;
        set
        {
            if (_exerciseEditPrompt == value) return;
            this.RaiseAndSetIfChanged(ref _exerciseEditPrompt, value ?? string.Empty);
            Interlocked.Increment(ref _exerciseEditGeneration);
            SetExerciseEditStatus(string.Empty);
            RaiseExerciseEditCanExecute();
        }
    }
    /// <summary>Current optional hint draft for the selected saved exercise; editing never writes.</summary>
    public string ExerciseEditHint
    {
        get => _exerciseEditHint;
        set
        {
            if (_exerciseEditHint == value) return;
            this.RaiseAndSetIfChanged(ref _exerciseEditHint, value ?? string.Empty);
            Interlocked.Increment(ref _exerciseEditGeneration);
            SetExerciseEditStatus(string.Empty);
            RaiseExerciseEditCanExecute();
        }
    }
    /// <summary>Localized outcome of the explicit selected-exercise save action.</summary>
    public string ExerciseEditStatus => _exerciseEditStatus;
    /// <summary>Field validation feedback for the selected saved exercise draft.</summary>
    public string ExerciseEditValidationStatus => CanEditSelectedExercise && _exerciseEditBaseline is not null &&
        (!IsValidExerciseText(ExerciseEditPrompt, required: true) || !IsValidExerciseText(ExerciseEditHint, required: false))
            ? Copy.InvalidExercise : string.Empty;
    /// <summary>Current required task draft; editing it never persists.</summary>
    public string ExercisePrompt
    {
        get => _exercisePrompt;
        set
        {
            if (_exercisePrompt == value) return;
            this.RaiseAndSetIfChanged(ref _exercisePrompt, value ?? string.Empty);
            Interlocked.Increment(ref _exerciseDraftGeneration);
            _exerciseDraftTouched = true;
            this.RaisePropertyChanged(nameof(CanCreateExercise));
            this.RaisePropertyChanged(nameof(ExerciseStatus));
            this.RaisePropertyChanged(nameof(ExerciseValidationStatus));
        }
    }
    /// <summary>Current optional plain-text hint draft; editing it never persists.</summary>
    public string ExerciseHint
    {
        get => _exerciseHint;
        set
        {
            if (_exerciseHint == value) return;
            this.RaiseAndSetIfChanged(ref _exerciseHint, value ?? string.Empty);
            Interlocked.Increment(ref _exerciseDraftGeneration);
            _exerciseDraftTouched = true;
            this.RaisePropertyChanged(nameof(CanCreateExercise));
            this.RaisePropertyChanged(nameof(ExerciseStatus));
            this.RaisePropertyChanged(nameof(ExerciseValidationStatus));
        }
    }
    /// <summary>Localized exercise list, validation and explicit-write status.</summary>
    public string ExerciseStatus => _exerciseStatus;
    /// <summary>Field-specific validation help, shown after a user edits an invalid exercise draft.</summary>
    public string ExerciseValidationStatus => _exerciseDraftTouched && CanUseExercises && SelectedLesson is not null &&
        (!IsValidExerciseText(ExercisePrompt, required: true) || !IsValidExerciseText(ExerciseHint, required: false))
            ? Copy.InvalidExercise : string.Empty;
    /// <summary>Whether a complete list was successfully read for the current path and activation.</summary>
    public bool HasLessonProgress => IsActive && !IsBusy && CanUseLessons && SelectedPath is not null &&
        _lessonListLoaded && _lessonStatus is LearningLessonsPresentationState.Empty or
            LearningLessonsPresentationState.Ready or LearningLessonsPresentationState.Created;

    /// <summary>Progress derived only from the loaded saved lessons, not editor drafts.</summary>
    public string LessonProgress => HasLessonProgress
        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, Copy.LessonProgressFormat,
            Lessons.Count(lesson => lesson.IsCompleted), Lessons.Count)
        : string.Empty;

    /// <summary>Visible non-color completion status of the selected saved lesson.</summary>
    public string SelectedLessonCompletionStatus => SelectedLesson is null ? string.Empty :
        SelectedLesson.IsCompleted ? Copy.LessonCompletedStatus : Copy.LessonOpenStatus;
    /// <summary>Label for the deliberate action that changes the selected lesson's completion state.</summary>
    public string SetLessonCompletionLabel => SelectedLesson?.IsCompleted == true
        ? Copy.MarkLessonOpen : Copy.MarkLessonCompleted;
    /// <summary>Localized outcome of the explicit selected-lesson completion action.</summary>
    public string LessonCompletionStatus => _lessonCompletionStatus;
    /// <summary>Localized outcome of the explicit selected-lesson rename action.</summary>
    public string LessonRenameStatus => _lessonRenameStatus;
    /// <summary>Localized outcome of the explicit selected-lesson text save action.</summary>
    public string LessonTextSaveStatus => _lessonTextSaveStatus;
    /// <summary>Safe lesson state message.</summary>
    public string LessonStatus
    {
        get
        {
            if (CanUseLessons && SelectedPath is not null && (LessonTitle.Length > 0 || LessonText.Length > 0) &&
                (!IsValidLessonTitle(LessonTitle) || LessonText.Length > WorkspaceLearningLesson.MaximumTextLength))
                return Copy.InvalidLesson;
            return _lessonStatus switch
            {
                LearningLessonsPresentationState.Unavailable => Copy.LessonsUnavailable,
                LearningLessonsPresentationState.Inactive => Copy.LessonsInactive,
                LearningLessonsPresentationState.Loading => Copy.LessonsLoading,
                LearningLessonsPresentationState.Empty => Copy.LessonsEmpty,
                LearningLessonsPresentationState.Ready => Copy.LessonsReady,
                LearningLessonsPresentationState.Created => Copy.LessonCreated,
                LearningLessonsPresentationState.Invalid => Copy.InvalidLesson,
                LearningLessonsPresentationState.PathNotFound => Copy.LessonPathMissing,
                LearningLessonsPresentationState.WorkspaceMismatch => Copy.WorkspaceMismatch,
                _ => Copy.LessonUnexpectedFailure
            };
        }
    }
    /// <summary>Current user-authored title for the separate create action.</summary>
    public string LessonTitle
    {
        get => _lessonTitle;
        set { if (_lessonTitle == value) return; this.RaiseAndSetIfChanged(ref _lessonTitle, value ?? string.Empty); this.RaisePropertyChanged(nameof(CanCreateLesson)); this.RaisePropertyChanged(nameof(LessonStatus)); }
    }
    /// <summary>Optional literal text for the separate create action.</summary>
    public string LessonText
    {
        get => _lessonText;
        set { if (_lessonText == value) return; this.RaiseAndSetIfChanged(ref _lessonText, value ?? string.Empty); this.RaisePropertyChanged(nameof(CanCreateLesson)); this.RaisePropertyChanged(nameof(LessonStatus)); }
    }
    /// <summary>Read-only selected lesson.</summary>
    public WorkspaceLearningLesson? SelectedLesson
    {
        get => _selectedLesson;
        set
        {
            if (ReferenceEquals(_selectedLesson, value)) return;
            // Replacing the collection row for the selected lesson can synchronously produce
            // null then the replacement instance from ListBox. Keep it the same target epoch.
            if (_replacingSelectedLessonId is not null && value is null) return;
            if (_replacingSelectedLessonId is { } sameLessonId && value?.Id == sameLessonId)
            {
                this.RaiseAndSetIfChanged(ref _selectedLesson, value);
                Interlocked.Increment(ref _lessonEditorGeneration);
                this.RaisePropertyChanged(nameof(SelectedLessonCompletionStatus));
                this.RaisePropertyChanged(nameof(SetLessonCompletionLabel));
                this.RaisePropertyChanged(nameof(SelectedLessonContent));
                this.RaisePropertyChanged(nameof(CanEditSelectedLessonTitle));
                this.RaisePropertyChanged(nameof(CanRenameLesson));
                this.RaisePropertyChanged(nameof(CanEditSelectedLessonText));
                this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
                this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
                this.RaisePropertyChanged(nameof(CanEditFlashcardDraft));
                this.RaisePropertyChanged(nameof(CanRefreshFlashcards));
                this.RaisePropertyChanged(nameof(CanCreateFlashcard));
                RaiseFlashcardEditCanExecute();
                return;
            }
            this.RaiseAndSetIfChanged(ref _selectedLesson, value);
            Interlocked.Increment(ref _lessonEditorGeneration);
            SelectedLessonTitle = value?.Title ?? string.Empty;
            SelectedLessonText = value?.Text ?? string.Empty;
            SetLessonRenameStatus(string.Empty);
            SetLessonTextSaveStatus(string.Empty);
            SetLessonCompletionStatus(string.Empty);
            Interlocked.Increment(ref _lessonTargetSelection);
            Interlocked.Increment(ref _exerciseSelection);
            Interlocked.Increment(ref _flashcardSelection);
            ClearExercises();
            ClearFlashcards();
            if (value is not null && CanUseExercises)
            {
                SetExerciseStatus(Copy.ExercisesLoading);
                RequestExerciseRefresh();
            }
            else SetExerciseStatus(_exerciseStore is null ? Copy.ExercisesUnavailable : Copy.ExercisesInactive);
            if (value is not null && CanUseFlashcards)
            {
                SetFlashcardStatus(Copy.FlashcardsLoading);
                RefreshFlashcardsCommand.Execute(Unit.Default).Subscribe();
            }
            else SetFlashcardStatus(_flashcardStore is null || !CanUseFlashcards
                ? Copy.FlashcardsUnavailable : Copy.FlashcardsInactive);
            this.RaisePropertyChanged(nameof(SelectedLessonContent));
            this.RaisePropertyChanged(nameof(SelectedLessonCompletionStatus));
            this.RaisePropertyChanged(nameof(SetLessonCompletionLabel));
            this.RaisePropertyChanged(nameof(ExerciseStatus));
            this.RaisePropertyChanged(nameof(CanEditSelectedLessonTitle));
            this.RaisePropertyChanged(nameof(CanRenameLesson));
            this.RaisePropertyChanged(nameof(CanEditSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
            this.RaisePropertyChanged(nameof(CanEditFlashcardDraft));
            this.RaisePropertyChanged(nameof(CanRefreshExercises));
            this.RaisePropertyChanged(nameof(CanEditExerciseDraft));
            this.RaisePropertyChanged(nameof(CanCreateExercise));
            this.RaisePropertyChanged(nameof(ExerciseStatus));
            this.RaisePropertyChanged(nameof(ExerciseValidationStatus));
            this.RaisePropertyChanged(nameof(CanRefreshFlashcards));
            this.RaisePropertyChanged(nameof(CanCreateFlashcard));
            RaiseFlashcardEditCanExecute();
            this.RaisePropertyChanged(nameof(FlashcardValidationStatus));
        }
    }
    /// <summary>User-authored title for the explicit rename action; editing it never writes.</summary>
    public string SelectedLessonTitle
    {
        get => _selectedLessonTitle;
        set
        {
            if (_selectedLessonTitle == value) return;
            this.RaiseAndSetIfChanged(ref _selectedLessonTitle, value ?? string.Empty);
            Interlocked.Increment(ref _lessonEditorGeneration);
            SetLessonRenameStatus(string.Empty);
            this.RaisePropertyChanged(nameof(CanRenameLesson));
        }
    }
    /// <summary>User-authored text draft for the explicit save action; editing it never writes.</summary>
    public string SelectedLessonText
    {
        get => _selectedLessonText;
        set
        {
            if (_selectedLessonText == value) return;
            this.RaiseAndSetIfChanged(ref _selectedLessonText, value ?? string.Empty);
            Interlocked.Increment(ref _lessonTextEditorGeneration);
            SetLessonTextSaveStatus(string.Empty);
            this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
        }
    }
    /// <summary>Displays lesson text literally, without parsing markup or commands.</summary>
    public string SelectedLessonContent => SelectedLesson?.Text ?? Copy.LessonContentEmpty;

    /// <summary>Attaches the view-owned dispatcher before this panel is activated.</summary>
    internal void AttachDispatcher(IUiDispatcher dispatcher) =>
        _uiDispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    /// <summary>Selected path; selecting it also loads its name into the editor.</summary>
    public WorkspaceLearningPath? SelectedPath
    {
        get => _selectedPath;
        set
        {
            if (ReferenceEquals(_selectedPath, value)) return;
            this.RaiseAndSetIfChanged(ref _selectedPath, value);
            InvalidateFileExport();
            if (value is not null) Name = value.Name;
            Interlocked.Increment(ref _lessonSelection);
            Interlocked.Increment(ref _exerciseSelection);
            ClearLessonSelection();
            ClearExercises();
            if (value is null)
                SetLessonStatus(_lessonStore is null ? LearningLessonsPresentationState.Unavailable : LearningLessonsPresentationState.Inactive);
            else if (_lessonStore is null)
                SetLessonStatus(LearningLessonsPresentationState.Unavailable);
            else if (!CanUseLessons)
                SetLessonStatus(LearningLessonsPresentationState.WorkspaceMismatch);
            else if (IsActive)
            {
                SetLessonStatus(LearningLessonsPresentationState.Loading);
                RequestLessonRefresh();
            }
            this.RaisePropertyChanged(nameof(CanRefreshLessons));
            this.RaisePropertyChanged(nameof(CanCreateLesson));
            this.RaisePropertyChanged(nameof(CanEditSelectedLessonTitle));
            this.RaisePropertyChanged(nameof(CanRenameLesson));
            this.RaisePropertyChanged(nameof(CanRename));
            this.RaisePropertyChanged(nameof(CanEditSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
            this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
            this.RaisePropertyChanged(nameof(CanRefreshExercises));
            this.RaisePropertyChanged(nameof(CanCreateExercise));
        }
    }

    private async Task<LearningLessonListResult> RunRefreshLessonsAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _lessonSelection);
        var pathId = SelectedPath?.Id;
        if (_lessonStore is null || pathId is null || !CanUseLessons)
            return new LearningLessonListResult(_lessonStore is null || pathId is null ? LearningLessonOperationStatus.NotFound : LearningLessonOperationStatus.WorkspaceMismatch, []);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        try
        {
            return await RunExclusiveAsync(async token =>
            {
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrentLessonSelection(generation, selection, pathId)) SetLessonListLoaded(false);
                }).ConfigureAwait(false);
                var result = await _lessonOperations.ListAsync(_workspaceId, _lessonStore, pathId, token).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (!IsCurrentLessonSelection(generation, selection, pathId)) return;
                    if (result.Status == LearningLessonOperationStatus.Completed)
                    {
                        Lessons.Clear(); foreach (var lesson in result.Lessons) Lessons.Add(lesson);
                        SelectedLesson = null;
                        SetLessonStatus(Lessons.Count == 0 ? LearningLessonsPresentationState.Empty : LearningLessonsPresentationState.Ready);
                        SetLessonListLoaded(true);
                    }
                    else SetLessonStatus(result.Status == LearningLessonOperationStatus.WorkspaceMismatch ? LearningLessonsPresentationState.WorkspaceMismatch : LearningLessonsPresentationState.PathNotFound);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token, generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { return new LearningLessonListResult(LearningLessonOperationStatus.NotFound, []); }
        catch (Exception)
        {
            await ReportLessonFailureAsync(generation, selection, pathId).ConfigureAwait(false);
            return new LearningLessonListResult(LearningLessonOperationStatus.NotFound, []);
        }
    }

    private async Task<LearningLessonWriteResult> RunCreateLessonAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _lessonCreateInFlight, 1, 0) != 0)
            return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        try
        {
            var generation = Volatile.Read(ref _activation);
            var selection = Volatile.Read(ref _lessonSelection);
            var pathId = SelectedPath?.Id;
            var title = LessonTitle;
            var text = LessonText;
            if (_lessonStore is null || pathId is null || !CanUseLessons)
                return new LearningLessonWriteResult(_lessonStore is null || pathId is null ? LearningLessonOperationStatus.NotFound : LearningLessonOperationStatus.WorkspaceMismatch, null);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var result = await _lessonOperations.CreateAsync(_workspaceId, _lessonStore, pathId, title, text, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!IsCurrentLessonSelection(generation, selection, pathId)) return;
                        if (result.Status == LearningLessonOperationStatus.Completed && result.Lesson is not null)
                        {
                            Lessons.Add(result.Lesson);
                            SelectedLesson = result.Lesson;
                            LessonTitle = string.Empty;
                            LessonText = string.Empty;
                            SetLessonStatus(LearningLessonsPresentationState.Created);
                        }
                        else SetLessonStatus(result.Status switch
                        {
                            LearningLessonOperationStatus.InvalidLesson => LearningLessonsPresentationState.Invalid,
                            LearningLessonOperationStatus.PathNotFound => LearningLessonsPresentationState.PathNotFound,
                            LearningLessonOperationStatus.WorkspaceMismatch => LearningLessonsPresentationState.WorkspaceMismatch,
                            _ => LearningLessonsPresentationState.UnexpectedFailure
                        });
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested) { return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null); }
            catch (Exception)
            {
                await ReportLessonFailureAsync(generation, selection, pathId).ConfigureAwait(false);
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _lessonCreateInFlight, 0); }
    }

    private async Task<LearningLessonWriteResult> RunRenameLessonAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _lessonRenameInFlight, 1, 0) != 0)
            return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _lessonEditorGeneration);
        var pathSelection = Volatile.Read(ref _lessonSelection);
        var pathId = SelectedPath?.Id;
        var selected = SelectedLesson;
        var title = SelectedLessonTitle;
        try
        {
            if (_lessonStore is null || pathId is null || selected is null || !CanUseLessons)
                return new LearningLessonWriteResult(_lessonStore is null || pathId is null || selected is null
                    ? LearningLessonOperationStatus.NotFound : LearningLessonOperationStatus.WorkspaceMismatch, null);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var result = await _lessonOperations.RenameAsync(_workspaceId, _lessonStore, pathId,
                        selected.Id, title, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        // A successful write remains authoritative for the current path's list even when
                        // another lesson is selected. The path/activation epoch still rejects stale results.
                        if (!IsCurrentLessonSelection(generation, pathSelection, pathId)) return;
                        if (result.Status == LearningLessonOperationStatus.Completed && result.Lesson is not null)
                        {
                            var editorWasCurrent = IsCurrentLessonEditor(generation, selection, pathId, selected.Id);
                            var editorDraft = SelectedLessonTitle;
                            var editorStatus = LessonRenameStatus;
                            var textDraft = SelectedLessonText;
                            var textStatus = LessonTextSaveStatus;
                            UpdateSavedLessonRow(result.Lesson, preserveTitleDraft: !editorWasCurrent,
                                editorDraft, editorStatus, preserveTextDraft: true, textDraft, textStatus);
                            if (editorWasCurrent)
                            {
                                SelectedLessonTitle = result.Lesson.Title;
                                SetLessonRenameStatus(Copy.LessonRenamed);
                            }
                        }
                        else if (IsCurrentLessonEditor(generation, selection, pathId, selected.Id)) SetLessonRenameStatus(result.Status switch
                        {
                            LearningLessonOperationStatus.InvalidLesson => Copy.InvalidLessonTitle,
                            LearningLessonOperationStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
                            LearningLessonOperationStatus.PathNotFound or LearningLessonOperationStatus.ParentMismatch or LearningLessonOperationStatus.NotFound => Copy.LessonRenameMissing,
                            _ => Copy.LessonUnexpectedFailure
                        });
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
            catch (Exception)
            {
                try { await DispatchToUiAsync(() => { if (IsCurrentLessonEditor(generation, selection, pathId, selected.Id) && IsActive) SetLessonRenameStatus(Copy.LessonUnexpectedFailure); }).ConfigureAwait(false); }
                catch (Exception) { }
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _lessonRenameInFlight, 0); }
    }

    private async Task<LearningLessonWriteResult> RunSaveLessonTextAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _lessonTextSaveInFlight, 1, 0) != 0)
            return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _lessonSelection);
        var editorGeneration = Volatile.Read(ref _lessonTextEditorGeneration);
        var pathId = SelectedPath?.Id;
        var selected = SelectedLesson;
        var text = SelectedLessonText;
        try
        {
            if (_lessonStore is null || pathId is null || selected is null || !CanUseLessons)
                return new LearningLessonWriteResult(_lessonStore is null || pathId is null || selected is null
                    ? LearningLessonOperationStatus.NotFound : LearningLessonOperationStatus.WorkspaceMismatch, null);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var result = await _lessonOperations.UpdateTextAsync(_workspaceId, _lessonStore, pathId,
                        selected.Id, text, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        // A successful write refreshes only that lesson's row while the same path remains active.
                        // Selection, status, and a different lesson's text draft stay owned by their user changes.
                        if (!IsCurrentLessonSelection(generation, selection, pathId)) return;
                        if (result.Status == LearningLessonOperationStatus.Completed && result.Lesson is not null)
                        {
                            var editorWasCurrent = IsCurrentLessonTextEditor(generation, selection, editorGeneration, pathId, selected.Id);
                            var titleDraft = SelectedLessonTitle;
                            var titleStatus = LessonRenameStatus;
                            var textDraft = SelectedLessonText;
                            var textStatus = LessonTextSaveStatus;
                            UpdateSavedLessonRow(result.Lesson, preserveTitleDraft: true, titleDraft, titleStatus,
                                preserveTextDraft: !editorWasCurrent, textDraft, textStatus);
                            if (editorWasCurrent)
                            {
                                SelectedLessonText = result.Lesson.Text ?? string.Empty;
                                SetLessonTextSaveStatus(Copy.LessonTextSaved);
                            }
                        }
                        else if (IsCurrentLessonTextEditor(generation, selection, editorGeneration, pathId, selected.Id))
                            SetLessonTextSaveStatus(result.Status switch
                            {
                                LearningLessonOperationStatus.InvalidLesson => Copy.InvalidLessonText,
                                LearningLessonOperationStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
                                LearningLessonOperationStatus.PathNotFound or LearningLessonOperationStatus.ParentMismatch or LearningLessonOperationStatus.NotFound => Copy.LessonTextSaveMissing,
                                _ => Copy.LessonTextSaveFailure
                            });
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
            catch (Exception)
            {
                try
                {
                    await DispatchToUiAsync(() =>
                    {
                        if (IsCurrentLessonTextEditor(generation, selection, editorGeneration, pathId, selected.Id) && IsActive)
                            SetLessonTextSaveStatus(Copy.LessonTextSaveFailure);
                    }).ConfigureAwait(false);
                }
                catch (Exception) { }
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _lessonTextSaveInFlight, 0); }
    }

    private async Task<LearningLessonWriteResult> RunSetLessonCompletionAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _lessonCompletionInFlight, 1, 0) != 0)
            return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        var pathSelection = Volatile.Read(ref _lessonSelection);
        var targetSelection = Volatile.Read(ref _lessonTargetSelection);
        var pathId = SelectedPath?.Id;
        var selected = SelectedLesson;
        var isCompleted = selected is not null && !selected.IsCompleted;
        try
        {
            if (_lessonStore is null || pathId is null || selected is null || !CanUseLessons)
                return new LearningLessonWriteResult(_lessonStore is null || pathId is null || selected is null
                    ? LearningLessonOperationStatus.NotFound : LearningLessonOperationStatus.WorkspaceMismatch, null);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var result = await _lessonOperations.SetCompletionAsync(_workspaceId, _lessonStore,
                        pathId, selected.Id, isCompleted, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!IsCurrentLessonSelection(generation, pathSelection, pathId)) return;
                        if (result.Status == LearningLessonOperationStatus.Completed && result.Lesson is not null)
                        {
                            var completionTargetWasCurrent = IsCurrentLessonCompletionSelection(generation,
                                pathSelection, targetSelection, pathId, selected.Id);
                            var titleDraft = SelectedLessonTitle;
                            var titleStatus = LessonRenameStatus;
                            var textDraft = SelectedLessonText;
                            var textStatus = LessonTextSaveStatus;
                            UpdateSavedLessonRow(result.Lesson, preserveTitleDraft: true, titleDraft, titleStatus,
                                preserveTextDraft: true, textDraft, textStatus);
                            if (completionTargetWasCurrent)
                                SetLessonCompletionStatus(Copy.LessonCompletionSaved);
                        }
                        else if (IsCurrentLessonCompletionSelection(generation, pathSelection, targetSelection,
                                     pathId, selected.Id))
                            SetLessonCompletionStatus(result.Status switch
                        {
                            LearningLessonOperationStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
                            LearningLessonOperationStatus.PathNotFound or LearningLessonOperationStatus.ParentMismatch or LearningLessonOperationStatus.NotFound => Copy.LessonCompletionMissing,
                            _ => Copy.LessonCompletionFailure
                            });
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
            catch (Exception)
            {
                try
                {
                    await DispatchToUiAsync(() =>
                    {
                        if (IsCurrentLessonCompletionSelection(generation, pathSelection, targetSelection,
                                pathId, selected.Id) && IsActive)
                            SetLessonCompletionStatus(Copy.LessonCompletionFailure);
                    }).ConfigureAwait(false);
                }
                catch (Exception) { }
                return new LearningLessonWriteResult(LearningLessonOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _lessonCompletionInFlight, 0); }
    }

    private async Task<LearningFlashcardListResult> RunRefreshFlashcardsAsync(CancellationToken commandToken)
    {
        SelectedFlashcard = null;
        var activation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _flashcardSelection);
        var pathId = SelectedPath?.Id;
        var lessonId = SelectedLesson?.Id;
        var store = _flashcardStore;
        if (store is null || pathId is null || lessonId is null || !CanUseFlashcards)
            return new LearningFlashcardListResult(store is null || lessonId is null
                ? LearningFlashcardOperationStatus.LessonNotFound : LearningFlashcardOperationStatus.WorkspaceMismatch, []);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        try
        {
            return await RunExclusiveAsync(async token =>
            {
                if (!IsCurrentFlashcardTarget(activation, selection, pathId, lessonId, store))
                    return new LearningFlashcardListResult(LearningFlashcardOperationStatus.LessonNotFound, []);
                var result = await _flashcardOperations.ListAsync(_workspaceId, store, lessonId, token).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (!IsCurrentFlashcardTarget(activation, selection, pathId, lessonId, store)) return;
                    if (result.Status == LearningFlashcardOperationStatus.Completed)
                    {
                        SelectedFlashcard = null;
                        Flashcards.Clear();
                        foreach (var card in result.Flashcards) Flashcards.Add(card);
                        _flashcardEditConflicts.RemoveWhere(item => item.LessonId == lessonId);
                        SetFlashcardStatus(Flashcards.Count == 0 ? Copy.FlashcardsEmpty : Copy.FlashcardsReady);
                    }
                    else SetFlashcardStatus(result.Status == LearningFlashcardOperationStatus.WorkspaceMismatch
                        ? Copy.WorkspaceMismatch : Copy.FlashcardLessonMissing);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token, activation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            await SetFlashcardStatusIfCurrentAsync(activation, selection, pathId, lessonId, store, Copy.FlashcardCancelled).ConfigureAwait(false);
            return new LearningFlashcardListResult(LearningFlashcardOperationStatus.LessonNotFound, []);
        }
        catch (Exception)
        {
            await SetFlashcardStatusIfCurrentAsync(activation, selection, pathId, lessonId, store, Copy.FlashcardFailure).ConfigureAwait(false);
            return new LearningFlashcardListResult(LearningFlashcardOperationStatus.LessonNotFound, []);
        }
    }

    private async Task<LearningFlashcardWriteResult> RunCreateFlashcardAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _flashcardCreateInFlight, 1, 0) != 0)
            return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.LessonNotFound, null);
        var activation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _flashcardSelection);
        var draftGeneration = Volatile.Read(ref _flashcardDraftGeneration);
        var pathId = SelectedPath?.Id;
        var lessonId = SelectedLesson?.Id;
        var front = FlashcardFront;
        var back = FlashcardBack;
        var store = _flashcardStore;
        try
        {
            if (store is null || pathId is null || lessonId is null || !CanUseFlashcards)
                return new LearningFlashcardWriteResult(store is null || lessonId is null
                    ? LearningFlashcardOperationStatus.LessonNotFound : LearningFlashcardOperationStatus.WorkspaceMismatch, null);
            if (!IsValidFlashcardSide(front) || !IsValidFlashcardSide(back))
            {
                await SetFlashcardStatusIfCurrentAsync(activation, selection, pathId, lessonId, store, Copy.InvalidFlashcard).ConfigureAwait(false);
                return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.InvalidFlashcard, null);
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var result = await _flashcardOperations.CreateAsync(_workspaceId, store, lessonId, front, back, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!IsCurrentFlashcardTarget(activation, selection, pathId, lessonId, store)) return;
                        if (result.Status == LearningFlashcardOperationStatus.Completed && result.Flashcard is not null)
                        {
                            Flashcards.Add(result.Flashcard);
                            if (draftGeneration == Volatile.Read(ref _flashcardDraftGeneration))
                            {
                                FlashcardFront = string.Empty;
                                FlashcardBack = string.Empty;
                                _flashcardDraftTouched = false;
                                this.RaisePropertyChanged(nameof(FlashcardValidationStatus));
                            }
                            SetFlashcardStatus(Copy.FlashcardCreated);
                        }
                        else SetFlashcardStatus(result.Status switch
                        {
                            LearningFlashcardOperationStatus.InvalidFlashcard => Copy.InvalidFlashcard,
                            LearningFlashcardOperationStatus.LessonLimitReached => Copy.FlashcardLimitReached,
                            LearningFlashcardOperationStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
                            LearningFlashcardOperationStatus.LessonNotFound => Copy.FlashcardLessonMissing,
                            _ => Copy.FlashcardFailure
                        });
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, activation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                await SetFlashcardStatusIfCurrentAsync(activation, selection, pathId, lessonId, store, Copy.FlashcardCancelled).ConfigureAwait(false);
                return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.LessonNotFound, null);
            }
            catch (Exception)
            {
                await SetFlashcardStatusIfCurrentAsync(activation, selection, pathId, lessonId, store, Copy.FlashcardFailure).ConfigureAwait(false);
                return new LearningFlashcardWriteResult(LearningFlashcardOperationStatus.LessonNotFound, null);
            }
        }
        finally { Volatile.Write(ref _flashcardCreateInFlight, 0); }
    }

    private async Task<LearningExerciseListResult> RunRefreshExercisesAsync(CancellationToken commandToken)
    {
        // A refresh is an explicit reload boundary. A previous edit baseline cannot silently
        // survive it, even if a reloaded row happens to have the same editable values.
        ClearSelectedExercise();
        var generation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _exerciseSelection);
        var pathId = SelectedPath?.Id;
        var lessonId = SelectedLesson?.Id;
        var store = _exerciseStore;
        if (store is null || pathId is null || lessonId is null || !CanUseExercises)
            return new LearningExerciseListResult(store is null || lessonId is null
                ? LearningExerciseOperationStatus.NotFound : LearningExerciseOperationStatus.WorkspaceMismatch, []);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        try
        {
            return await RunExclusiveAsync(async token =>
            {
                var result = await _exerciseOperations.ListAsync(_workspaceId, store, lessonId, token).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (!IsCurrentExerciseTarget(generation, selection, pathId, lessonId, store)) return;
                    if (result.Status == LearningExerciseOperationStatus.Completed)
                    {
                        ClearSelectedExercise();
                        Exercises.Clear();
                        foreach (var exercise in result.Exercises) Exercises.Add(exercise);
                        _exerciseEditConflicts.RemoveWhere(conflict =>
                            string.Equals(conflict.LessonId, lessonId, StringComparison.Ordinal));
                        SetExerciseStatus(Exercises.Count == 0 ? Copy.ExercisesEmpty : Copy.ExercisesReady);
                    }
                    else SetExerciseStatus(result.Status == LearningExerciseOperationStatus.WorkspaceMismatch
                        ? Copy.WorkspaceMismatch : Copy.ExerciseLessonMissing);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token, generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            await SetExerciseStatusIfCurrentAsync(generation, selection, pathId, lessonId, store, Copy.ExerciseCancelled).ConfigureAwait(false);
            return new LearningExerciseListResult(LearningExerciseOperationStatus.NotFound, []);
        }
        catch (Exception)
        {
            await SetExerciseStatusIfCurrentAsync(generation, selection, pathId, lessonId, store, Copy.ExerciseFailure).ConfigureAwait(false);
            return new LearningExerciseListResult(LearningExerciseOperationStatus.NotFound, []);
        }
    }

    private async Task<LearningExerciseWriteResult> RunCreateExerciseAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _exerciseCreateInFlight, 1, 0) != 0)
            return new LearningExerciseWriteResult(LearningExerciseOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        var selection = Volatile.Read(ref _exerciseSelection);
        var draftGeneration = Volatile.Read(ref _exerciseDraftGeneration);
        var pathId = SelectedPath?.Id;
        var lessonId = SelectedLesson?.Id;
        var prompt = ExercisePrompt;
        var hint = ExerciseHint;
        var store = _exerciseStore;
        try
        {
            if (store is null || pathId is null || lessonId is null || !CanUseExercises)
                return new LearningExerciseWriteResult(store is null || lessonId is null
                    ? LearningExerciseOperationStatus.NotFound : LearningExerciseOperationStatus.WorkspaceMismatch, null);
            if (!IsValidExerciseText(prompt, required: true) || !IsValidExerciseText(hint, required: false))
            {
                await SetExerciseStatusIfCurrentAsync(generation, selection, pathId, lessonId, store, Copy.InvalidExercise).ConfigureAwait(false);
                return new LearningExerciseWriteResult(LearningExerciseOperationStatus.InvalidExercise, null);
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var result = await _exerciseOperations.CreateAsync(_workspaceId, store, lessonId, prompt,
                        hint, token).ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!IsCurrentExerciseTarget(generation, selection, pathId, lessonId, store)) return;
                        if (result.Status == LearningExerciseOperationStatus.Completed && result.Exercise is not null)
                        {
                            Exercises.Add(result.Exercise);
                            if (draftGeneration == Volatile.Read(ref _exerciseDraftGeneration))
                            {
                                ExercisePrompt = string.Empty;
                                ExerciseHint = string.Empty;
                                _exerciseDraftTouched = false;
                                this.RaisePropertyChanged(nameof(ExerciseValidationStatus));
                            }
                            SetExerciseStatus(Copy.ExerciseCreated);
                        }
                        else SetExerciseStatus(result.Status switch
                        {
                            LearningExerciseOperationStatus.InvalidExercise => Copy.InvalidExercise,
                            LearningExerciseOperationStatus.LessonLimitReached => Copy.ExerciseLimitReached,
                            LearningExerciseOperationStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
                            LearningExerciseOperationStatus.LessonNotFound => Copy.ExerciseLessonMissing,
                            _ => Copy.ExerciseFailure
                        });
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                await SetExerciseStatusIfCurrentAsync(generation, selection, pathId, lessonId, store, Copy.ExerciseCancelled).ConfigureAwait(false);
                return new LearningExerciseWriteResult(LearningExerciseOperationStatus.NotFound, null);
            }
            catch (Exception)
            {
                await SetExerciseStatusIfCurrentAsync(generation, selection, pathId, lessonId, store, Copy.ExerciseFailure).ConfigureAwait(false);
                return new LearningExerciseWriteResult(LearningExerciseOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _exerciseCreateInFlight, 0); }
    }

    private async Task<LearningExerciseEditResult> RunSaveExerciseEditAsync(CancellationToken commandToken)
    {
        if (Interlocked.CompareExchange(ref _exerciseEditInFlight, 1, 0) != 0)
            return new LearningExerciseEditResult(LearningExerciseOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        var lessonSelection = Volatile.Read(ref _exerciseSelection);
        var editSelection = Volatile.Read(ref _exerciseEditSelection);
        var draftGeneration = Volatile.Read(ref _exerciseEditGeneration);
        var pathId = SelectedPath?.Id;
        var lessonId = SelectedLesson?.Id;
        var selected = SelectedExercise;
        var baseline = _exerciseEditBaseline;
        var prompt = ExerciseEditPrompt;
        var hint = ExerciseEditHint;
        var store = _exerciseStore;
        try
        {
            if (store is null || pathId is null || lessonId is null || selected is null || baseline is null ||
                !CanUseExercises || !string.Equals(selected.LessonId, lessonId, StringComparison.Ordinal))
                return new LearningExerciseEditResult(store is null ? LearningExerciseOperationStatus.NotFound :
                    LearningExerciseOperationStatus.WorkspaceMismatch, null);
            if (!IsValidExerciseText(prompt, required: true) || !IsValidExerciseText(hint, required: false))
            {
                await SetExerciseEditStatusIfCurrentAsync(generation, lessonSelection, editSelection, draftGeneration,
                    pathId, lessonId, selected.Id, store, Copy.InvalidExercise).ConfigureAwait(false);
                return new LearningExerciseEditResult(LearningExerciseOperationStatus.InvalidExercise, null);
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
            try
            {
                return await RunExclusiveAsync(async token =>
                {
                    var targetStillCurrent = false;
                    await DispatchToUiAsync(() =>
                    {
                        targetStillCurrent = IsCurrentExerciseEditTarget(generation, lessonSelection, editSelection,
                            draftGeneration, pathId, lessonId, selected.Id, store, baseline);
                    }).ConfigureAwait(false);
                    if (!targetStillCurrent)
                        return new LearningExerciseEditResult(LearningExerciseOperationStatus.NotFound, null);
                    var result = await _exerciseOperations.UpdateAsync(_workspaceId, store, baseline, prompt, hint, token)
                        .ConfigureAwait(false);
                    await DispatchToUiAsync(() =>
                    {
                        if (!IsCurrentExerciseEditTarget(generation, lessonSelection, editSelection, draftGeneration,
                                pathId, lessonId, selected.Id, store, baseline)) return;
                        if (result.Status == LearningExerciseOperationStatus.Completed && result.Exercise is not null &&
                            string.Equals(result.Exercise.Id, selected.Id, StringComparison.Ordinal) &&
                            string.Equals(result.Exercise.LessonId, lessonId, StringComparison.Ordinal))
                        {
                            var index = -1;
                            for (var itemIndex = 0; itemIndex < Exercises.Count; itemIndex++)
                                if (Exercises[itemIndex].Id == selected.Id) { index = itemIndex; break; }
                            if (index >= 0)
                            {
                                _replacingSelectedExerciseId = selected.Id;
                                try { Exercises[index] = result.Exercise; }
                                finally { _replacingSelectedExerciseId = null; }
                                _selectedExercise = result.Exercise;
                                _exerciseEditBaseline = LearningExerciseEditBaseline.Capture(_workspaceId, result.Exercise);
                                this.RaisePropertyChanged(nameof(SelectedExercise));
                            }
                            ExerciseEditPrompt = result.Exercise.Prompt;
                            ExerciseEditHint = result.Exercise.SolutionHint ?? string.Empty;
                            SetExerciseEditStatus(Copy.ExerciseEditSaved);
                        }
                        else
                        {
                            if (result.Status == LearningExerciseOperationStatus.Stale)
                            {
                                _exerciseEditConflicts.Add((lessonId, selected.Id));
                            }
                            SetExerciseEditStatus(result.Status switch
                            {
                                LearningExerciseOperationStatus.InvalidExercise => Copy.InvalidExercise,
                                LearningExerciseOperationStatus.Stale => Copy.ExerciseEditConflict,
                                LearningExerciseOperationStatus.WorkspaceMismatch => Copy.WorkspaceMismatch,
                                LearningExerciseOperationStatus.LessonMismatch or LearningExerciseOperationStatus.LessonNotFound => Copy.ExerciseLessonMissing,
                                LearningExerciseOperationStatus.NotFound => Copy.ExerciseEditMissing,
                                _ => Copy.ExerciseEditFailure
                            });
                            RaiseExerciseEditCanExecute();
                        }
                    }).ConfigureAwait(false);
                    return result;
                }, linked.Token, generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                await SetExerciseEditStatusIfCurrentAsync(generation, lessonSelection, editSelection, draftGeneration,
                    pathId, lessonId, selected.Id, store, Copy.ExerciseEditCancelled).ConfigureAwait(false);
                return new LearningExerciseEditResult(LearningExerciseOperationStatus.NotFound, null);
            }
            catch (Exception)
            {
                await SetExerciseEditStatusIfCurrentAsync(generation, lessonSelection, editSelection, draftGeneration,
                    pathId, lessonId, selected.Id, store, Copy.ExerciseEditFailure).ConfigureAwait(false);
                return new LearningExerciseEditResult(LearningExerciseOperationStatus.NotFound, null);
            }
        }
        finally { Volatile.Write(ref _exerciseEditInFlight, 0); }
    }

    private async Task SetExerciseEditStatusIfCurrentAsync(int generation, int lessonSelection, int editSelection,
        int draftGeneration, string? pathId, string? lessonId, string exerciseId,
        IWorkspaceLearningExerciseStore? store, string status)
    {
        if (pathId is null || lessonId is null || store is null) return;
        try
        {
            await DispatchToUiAsync(() =>
            {
                if (IsCurrentExerciseEditTarget(generation, lessonSelection, editSelection, draftGeneration,
                        pathId, lessonId, exerciseId, store, _exerciseEditBaseline)) SetExerciseEditStatus(status);
            }).ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private bool IsCurrentExerciseEditTarget(int generation, int lessonSelection, int editSelection, int draftGeneration,
        string pathId, string lessonId, string exerciseId, IWorkspaceLearningExerciseStore store,
        LearningExerciseEditBaseline? baseline) => IsCurrentExerciseTarget(generation, lessonSelection, pathId, lessonId, store) &&
        editSelection == Volatile.Read(ref _exerciseEditSelection) && draftGeneration == Volatile.Read(ref _exerciseEditGeneration) &&
        SelectedExercise?.Id == exerciseId && baseline is not null && ReferenceEquals(baseline, _exerciseEditBaseline);

    private void ClearSelectedExercise()
    {
        _selectedExercise = null;
        ClearAttemptSelection();
        _exerciseEditBaseline = null;
        // Clearing the selection or changing lessons must not erase unresolved conflicts.
        // Only a successful current refresh clears the conflicts for that lesson.
        Interlocked.Increment(ref _exerciseEditSelection);
        Interlocked.Increment(ref _exerciseEditGeneration);
        _exerciseEditPrompt = string.Empty;
        _exerciseEditHint = string.Empty;
        _exerciseEditStatus = string.Empty;
        this.RaisePropertyChanged(nameof(SelectedExercise));
        this.RaisePropertyChanged(nameof(ExerciseEditPrompt));
        this.RaisePropertyChanged(nameof(ExerciseEditHint));
        this.RaisePropertyChanged(nameof(ExerciseEditStatus));
        this.RaisePropertyChanged(nameof(ExerciseEditValidationStatus));
        RaiseExerciseEditCanExecute();
    }

    private void SetExerciseEditStatus(string value)
    {
        if (_exerciseEditStatus == value) return;
        _exerciseEditStatus = value;
        this.RaisePropertyChanged(nameof(ExerciseEditStatus));
    }

    private void RaiseExerciseEditCanExecute()
    {
        this.RaisePropertyChanged(nameof(CanEditSelectedExercise));
        this.RaisePropertyChanged(nameof(CanSaveExerciseEdit));
        this.RaisePropertyChanged(nameof(ExerciseEditValidationStatus));
    }

    private async Task SetExerciseStatusIfCurrentAsync(int generation, int selection, string? pathId,
        string? lessonId, IWorkspaceLearningExerciseStore? store, string status)
    {
        if (pathId is null || lessonId is null || store is null) return;
        try
        {
            await DispatchToUiAsync(() =>
            {
                if (IsCurrentExerciseTarget(generation, selection, pathId, lessonId, store)) SetExerciseStatus(status);
            }).ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private bool IsCurrentExerciseTarget(int generation, int selection, string pathId, string lessonId,
        IWorkspaceLearningExerciseStore store) => IsCurrent(generation) &&
        selection == Volatile.Read(ref _exerciseSelection) && ReferenceEquals(store, _exerciseStore) &&
        string.Equals(store.WorkspaceId, _workspaceId.Value, StringComparison.Ordinal) &&
        string.Equals(SelectedPath?.Id, pathId, StringComparison.Ordinal) &&
        string.Equals(SelectedLesson?.Id, lessonId, StringComparison.Ordinal);

    private async Task SetFlashcardStatusIfCurrentAsync(int activation, int selection, string? pathId,
        string? lessonId, IWorkspaceLearningFlashcardStore? store, string status)
    {
        if (pathId is null || lessonId is null || store is null) return;
        try
        {
            await DispatchToUiAsync(() =>
            {
                if (IsCurrentFlashcardTarget(activation, selection, pathId, lessonId, store)) SetFlashcardStatus(status);
            }).ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private bool IsCurrentFlashcardTarget(int activation, int selection, string pathId, string lessonId,
        IWorkspaceLearningFlashcardStore store) => IsCurrent(activation) &&
        selection == Volatile.Read(ref _flashcardSelection) && ReferenceEquals(store, _flashcardStore) &&
        string.Equals(store.WorkspaceId, _workspaceId.Value, StringComparison.Ordinal) &&
        string.Equals(SelectedPath?.Id, pathId, StringComparison.Ordinal) &&
        string.Equals(SelectedLesson?.Id, lessonId, StringComparison.Ordinal);

    private void ClearFlashcards()
    {
        SelectedFlashcard = null;
        Flashcards.Clear();
        FlashcardFront = string.Empty;
        FlashcardBack = string.Empty;
        _flashcardDraftTouched = false;
        this.RaisePropertyChanged(nameof(FlashcardValidationStatus));
        SetFlashcardStatus(_flashcardStore is null || !CanUseFlashcards ? Copy.FlashcardsUnavailable :
            SelectedLesson is null ? Copy.FlashcardsInactive : Copy.FlashcardsLoading);
    }

    private void SetFlashcardStatus(string value)
    {
        if (_flashcardStatus == value) return;
        _flashcardStatus = value;
        this.RaisePropertyChanged(nameof(FlashcardStatus));
    }

    private void RequestExerciseRefresh()
    {
        if (!IsActive || !CanUseExercises || SelectedPath is null || SelectedLesson is null) return;
        if (IsBusy)
        {
            _exerciseRefreshPending = true;
            return;
        }
        _exerciseRefreshPending = false;
        RefreshExercisesCommand.Execute(Unit.Default).Subscribe();
    }

    private void ClearExercises()
    {
        Exercises.Clear();
        ClearSelectedExercise();
        ExercisePrompt = string.Empty;
        ExerciseHint = string.Empty;
        _exerciseDraftTouched = false;
        this.RaisePropertyChanged(nameof(ExerciseValidationStatus));
        SetExerciseStatus(_exerciseStore is null ? Copy.ExercisesUnavailable :
            SelectedLesson is null ? Copy.ExercisesInactive : Copy.ExercisesLoading);
    }

    private void SetExerciseStatus(string value)
    {
        if (_exerciseStatus == value) return;
        _exerciseStatus = value;
        this.RaisePropertyChanged(nameof(ExerciseStatus));
    }

    private void UpdateSavedLessonRow(WorkspaceLearningLesson saved, bool preserveTitleDraft, string titleDraft,
        string titleStatus, bool preserveTextDraft, string textDraft, string textStatus)
    {
        var selectedId = SelectedLesson?.Id;
        var index = -1;
        for (var itemIndex = 0; itemIndex < Lessons.Count; itemIndex++)
        {
            if (Lessons[itemIndex].Id != saved.Id) continue;
            index = itemIndex;
            break;
        }
        // Replacing this selected lesson's row is an object refresh, not a target change.
        // ListBox may synchronously report null and then the new instance during replacement.
        if (index >= 0 && selectedId == saved.Id)
        {
            _replacingSelectedLessonId = selectedId;
            try
            {
                Lessons[index] = saved;
                var selectedRow = Lessons.FirstOrDefault(lesson => lesson.Id == selectedId);
                if (selectedRow is not null && !ReferenceEquals(SelectedLesson, selectedRow)) SelectedLesson = selectedRow;
            }
            finally { _replacingSelectedLessonId = null; }
        }
        else if (index >= 0) Lessons[index] = saved;
        if (preserveTitleDraft)
        {
            SelectedLessonTitle = titleDraft;
            SetLessonRenameStatus(titleStatus);
        }
        if (preserveTextDraft)
        {
            SelectedLessonText = textDraft;
            SetLessonTextSaveStatus(textStatus);
        }
        this.RaisePropertyChanged(nameof(SelectedLessonContent));
    }

    private bool IsCurrentLessonEditor(int generation, int selection, string pathId, string lessonId) =>
        IsCurrent(generation) && selection == Volatile.Read(ref _lessonEditorGeneration) &&
        SelectedPath?.Id == pathId && SelectedLesson?.Id == lessonId;

    private bool IsCurrentLessonTextEditor(int generation, int selection, int editorGeneration, string pathId, string lessonId) =>
        IsCurrent(generation) && selection == Volatile.Read(ref _lessonSelection) &&
        editorGeneration == Volatile.Read(ref _lessonTextEditorGeneration) &&
        SelectedPath?.Id == pathId && SelectedLesson?.Id == lessonId;

    private bool IsCurrentLessonCompletionSelection(int generation, int pathSelection, int targetSelection,
        string pathId, string lessonId) =>
        IsCurrentLessonSelection(generation, pathSelection, pathId) &&
        targetSelection == Volatile.Read(ref _lessonTargetSelection) && SelectedLesson?.Id == lessonId;

    private void SetLessonRenameStatus(string value)
    {
        if (_lessonRenameStatus == value) return;
        _lessonRenameStatus = value;
        this.RaisePropertyChanged(nameof(LessonRenameStatus));
    }

    private void SetLessonTextSaveStatus(string value)
    {
        if (_lessonTextSaveStatus == value) return;
        _lessonTextSaveStatus = value;
        this.RaisePropertyChanged(nameof(LessonTextSaveStatus));
    }

    private void SetLessonCompletionStatus(string value)
    {
        if (_lessonCompletionStatus == value) return;
        _lessonCompletionStatus = value;
        this.RaisePropertyChanged(nameof(LessonCompletionStatus));
    }

    private async Task ReportLessonFailureAsync(int generation, int selection, string pathId)
    {
        try { await DispatchToUiAsync(() => { if (IsCurrentLessonSelection(generation, selection, pathId)) SetLessonStatus(LearningLessonsPresentationState.UnexpectedFailure); }).ConfigureAwait(false); }
        catch (Exception) { }
    }

    private bool IsCurrentLessonSelection(int generation, int selection, string pathId) =>
        IsCurrent(generation) && selection == Volatile.Read(ref _lessonSelection) && SelectedPath?.Id == pathId;

    private void ClearLessonSelection()
    {
        SetLessonListLoaded(false);
        Lessons.Clear();
        SelectedLesson = null;
        LessonTitle = string.Empty;
        LessonText = string.Empty;
    }

    private void RequestLessonRefresh()
    {
        var pathId = SelectedPath?.Id;
        if (!IsActive || pathId is null) return;
        if (IsBusy)
        {
            _lessonRefreshPending = true;
            return;
        }
        _lessonRefreshPending = false;
        RefreshLessonsCommand.Execute(Unit.Default).Subscribe();
    }

    private void SetLessonStatus(LearningLessonsPresentationState state)
    {
        if (_lessonStatus == state) return;
        _lessonStatus = state;
        this.RaisePropertyChanged(nameof(LessonStatus));
        RaiseLessonProgress();
    }

    private void SetLessonListLoaded(bool loaded)
    {
        if (_lessonListLoaded == loaded) return;
        _lessonListLoaded = loaded;
        RaiseLessonProgress();
    }

    private void RaiseLessonProgress()
    {
        this.RaisePropertyChanged(nameof(HasLessonProgress));
        this.RaisePropertyChanged(nameof(LessonProgress));
    }

    /// <summary>Current name editor value.</summary>
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            this.RaiseAndSetIfChanged(ref _name, value ?? string.Empty);
            this.RaisePropertyChanged(nameof(CanCreate));
            this.RaisePropertyChanged(nameof(CanRename));
        }
    }

    /// <summary>Localized result or validation state.</summary>
    public string Status
    {
        get => _status switch
        {
            LearningPathsPresentationState.Loading => Copy.Loading,
            LearningPathsPresentationState.Empty => Copy.Empty,
            LearningPathsPresentationState.Ready => Copy.Ready,
            LearningPathsPresentationState.Created => Copy.Created,
            LearningPathsPresentationState.Renamed => Copy.Renamed,
            LearningPathsPresentationState.InvalidName => Copy.InvalidName,
            LearningPathsPresentationState.WorkspaceMismatch => Copy.WorkspaceMismatch,
            LearningPathsPresentationState.Unavailable => Copy.Unavailable,
            _ => Copy.UnexpectedFailure
        };
    }

    /// <summary>Sets the panel language while preserving its captured workspace.</summary>
    public UiLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            var previousCopy = Copy;
            this.RaiseAndSetIfChanged(ref _language, value);
            _exerciseStatus = ReprojectExerciseStatus(_exerciseStatus, previousCopy, Copy);
            _flashcardStatus = ReprojectFlashcardStatus(_flashcardStatus, previousCopy, Copy);
            _exerciseEditStatus = ReprojectExerciseEditStatus(_exerciseEditStatus, previousCopy, Copy);
            this.RaisePropertyChanged(nameof(Copy));
            ReprojectAttempts();
            this.RaisePropertyChanged(nameof(ReferenceCopy));
            this.RaisePropertyChanged(nameof(ExportCopy));
            RaiseExportProperties();
            RaiseReferenceProperties();
            this.RaisePropertyChanged(nameof(Status));
            this.RaisePropertyChanged(nameof(LessonStatus));
            RaiseLessonProgress();
            this.RaisePropertyChanged(nameof(ExerciseStatus));
            this.RaisePropertyChanged(nameof(ExerciseEditStatus));
            this.RaisePropertyChanged(nameof(ExerciseValidationStatus));
            this.RaisePropertyChanged(nameof(ExerciseEditValidationStatus));
            this.RaisePropertyChanged(nameof(FlashcardStatus));
            this.RaisePropertyChanged(nameof(FlashcardEditStatus));
            this.RaisePropertyChanged(nameof(FlashcardEditValidationStatus));
            this.RaisePropertyChanged(nameof(FlashcardValidationStatus));
            SetLessonRenameStatus(string.Empty);
            SetLessonTextSaveStatus(string.Empty);
            SetLessonCompletionStatus(string.Empty);
            this.RaisePropertyChanged(nameof(SelectedLessonContent));
            this.RaisePropertyChanged(nameof(SelectedLessonCompletionStatus));
            this.RaisePropertyChanged(nameof(SetLessonCompletionLabel));
        }
    }

    private async Task<LearningPathListResult> RunRefreshAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        try
        {
            return await RunExclusiveAsync(async cancellationToken =>
            {
                var result = await _operations.ListAsync(_workspaceId, _store, cancellationToken).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrent(generation)) ApplyList(result, generation);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token, generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new LearningPathListResult(LearningPathOperationStatus.NotFound, []);
        }
        catch (Exception)
        {
            await ReportUnexpectedFailureAsync(generation).ConfigureAwait(false);
            return new LearningPathListResult(LearningPathOperationStatus.NotFound, []);
        }
    }

    private async Task<LearningPathWriteResult> RunCreateAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        var name = Name;
        try
        {
            return await RunExclusiveAsync(async cancellationToken =>
            {
                LearningPathWriteResult result;
                try { result = await _operations.CreateAsync(_workspaceId, _store, name, cancellationToken).ConfigureAwait(false); }
                catch (ArgumentException) { result = new LearningPathWriteResult(LearningPathOperationStatus.InvalidName, null); }
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrent(generation)) ApplyWrite(result, generation, created: true);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token, generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
        catch (Exception)
        {
            await ReportUnexpectedFailureAsync(generation).ConfigureAwait(false);
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
    }

    private async Task<LearningPathWriteResult> RunRenameAsync(CancellationToken commandToken)
    {
        var selected = SelectedPath;
        if (selected is null) return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        var name = Name;
        try
        {
            return await RunExclusiveAsync(async cancellationToken =>
            {
                var result = await _operations.RenameAsync(_workspaceId, _store, selected.Id, name, cancellationToken).ConfigureAwait(false);
                await DispatchToUiAsync(() =>
                {
                    if (IsCurrent(generation)) ApplyWrite(result, generation, created: false);
                }).ConfigureAwait(false);
                return result;
            }, linked.Token, generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
        catch (Exception)
        {
            await ReportUnexpectedFailureAsync(generation).ConfigureAwait(false);
            return new LearningPathWriteResult(LearningPathOperationStatus.NotFound, null);
        }
    }

    private async Task ReportUnexpectedFailureAsync(int generation)
    {
        try
        {
            await DispatchToUiAsync(() =>
            {
                if (IsCurrent(generation)) SetStatus(LearningPathsPresentationState.UnexpectedFailure);
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Do not re-emit a UI-dispatch failure through ReactiveCommand's untagged exception stream.
        }
    }

    private async Task<T> RunExclusiveAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken, int? generation = null)
    {
        using var protection = WindowOperations?.TryBeginShutdownProtectedOperation();
        if (WindowOperations is not null && protection is null)
            throw new InvalidOperationException("The owning window is shutting down.");
        Interlocked.Increment(ref _pendingOperations);
        try
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await DispatchToUiAsync(() => SetBusy(true)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return await operation(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                try { await DispatchToUiAsync(() => { if (generation is null || IsCurrent(generation.Value)) SetBusy(false); }).ConfigureAwait(false); }
                finally { _operationGate.Release(); }
            }
        }
        finally { Interlocked.Decrement(ref _pendingOperations); }
    }

    private Task DispatchToUiAsync(Action action) => (_uiDispatcher ??
        throw new InvalidOperationException("The learning-path view must attach its UI dispatcher before activation."))
        .InvokeAsync(action);

    private void ApplyList(LearningPathListResult result, int generation)
    {
        if (!IsCurrent(generation)) return;
        if (!CanEdit || result.Status == LearningPathOperationStatus.WorkspaceMismatch)
        {
            Paths.Clear(); SelectedPath = null; SetStatus(LearningPathsPresentationState.WorkspaceMismatch); return;
        }
        var selectedId = SelectedPath?.Id;
        Paths.Clear();
        foreach (var path in result.Paths) Paths.Add(path);
        SelectedPath = Paths.FirstOrDefault(path => path.Id == selectedId);
        SetStatus(Paths.Count == 0 ? LearningPathsPresentationState.Empty : LearningPathsPresentationState.Ready);
    }

    private void ApplyWrite(LearningPathWriteResult result, int generation, bool created)
    {
        if (!IsCurrent(generation)) return;
        SetStatus(result.Status switch
        {
            LearningPathOperationStatus.Completed => created ? LearningPathsPresentationState.Created : LearningPathsPresentationState.Renamed,
            LearningPathOperationStatus.InvalidName => LearningPathsPresentationState.InvalidName,
            LearningPathOperationStatus.WorkspaceMismatch => LearningPathsPresentationState.WorkspaceMismatch,
            _ => LearningPathsPresentationState.Unavailable
        });
        if (result.Status == LearningPathOperationStatus.Completed && result.Path is not null)
        {
            var index = -1;
            for (var itemIndex = 0; itemIndex < Paths.Count; itemIndex++)
            {
                if (Paths[itemIndex].Id != result.Path.Id) continue;
                index = itemIndex;
                break;
            }
            if (created && index < 0) Paths.Add(result.Path);
            else if (!created && index >= 0) Paths[index] = result.Path;
            SelectedPath = result.Path;
            Name = result.Path.Name;
        }
    }

    private bool IsCurrent(int generation) => IsActive && generation == Volatile.Read(ref _activation);
    private void SetStatus(LearningPathsPresentationState state)
    {
        if (_status == state) return;
        _status = state;
        this.RaisePropertyChanged(nameof(Status));
    }

    private void SetBusy(bool isBusy)
    {
        if (_isBusy == isBusy) return;
        _isBusy = isBusy;
        this.RaisePropertyChanged(nameof(IsBusy));
        RaiseExportProperties();
        RaiseLessonProgress();
        this.RaisePropertyChanged(nameof(CanRefresh));
        this.RaisePropertyChanged(nameof(CanCreate));
        this.RaisePropertyChanged(nameof(CanRename));
        this.RaisePropertyChanged(nameof(CanRefreshLessons));
        this.RaisePropertyChanged(nameof(CanCreateLesson));
        this.RaisePropertyChanged(nameof(CanEditSelectedLessonTitle));
        this.RaisePropertyChanged(nameof(CanRenameLesson));
        this.RaisePropertyChanged(nameof(CanEditSelectedLessonText));
        this.RaisePropertyChanged(nameof(CanSaveSelectedLessonText));
        this.RaisePropertyChanged(nameof(CanSetLessonCompletion));
        this.RaisePropertyChanged(nameof(CanRefreshExercises));
        this.RaisePropertyChanged(nameof(CanEditExerciseDraft));
        this.RaisePropertyChanged(nameof(CanCreateExercise));
        this.RaisePropertyChanged(nameof(CanSaveExerciseEdit));
        this.RaisePropertyChanged(nameof(CanRefreshFlashcards));
        this.RaisePropertyChanged(nameof(CanEditFlashcardDraft));
        this.RaisePropertyChanged(nameof(CanCreateFlashcard));
        RaiseFlashcardEditCanExecute();
        RaiseAttemptCanExecute();
        if (!isBusy && _lessonRefreshPending)
        {
            _lessonRefreshPending = false;
            RequestLessonRefresh();
        }
        if (!isBusy && _exerciseRefreshPending)
        {
            _exerciseRefreshPending = false;
            RequestExerciseRefresh();
        }
    }

    private static bool IsValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= WorkspaceLearningPath.MaximumNameLength;
    private static bool IsValidLessonTitle(string? title) => !string.IsNullOrWhiteSpace(title) && title.Trim().Length <= WorkspaceLearningLesson.MaximumTitleLength;
    private static bool IsValidExerciseText(string? text, bool required) =>
        (!required || !string.IsNullOrWhiteSpace(text)) && text is not null && text.Length <= WorkspaceLearningExercise.MaximumTextLength;
    private static bool IsValidFlashcardSide(string? text) => !string.IsNullOrWhiteSpace(text) &&
        text.Length <= WorkspaceLearningFlashcard.MaximumSideLength && HasValidUtf16(text);

    private static bool HasValidUtf16(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])) return false;
                index++;
            }
            else if (char.IsLowSurrogate(text[index])) return false;
        }
        return true;
    }

    private static string ReprojectFlashcardStatus(string status, LearningPathsCopy previous, LearningPathsCopy current) => status switch
    {
        var value when value == previous.FlashcardsUnavailable => current.FlashcardsUnavailable,
        var value when value == previous.FlashcardsInactive => current.FlashcardsInactive,
        var value when value == previous.FlashcardsLoading => current.FlashcardsLoading,
        var value when value == previous.FlashcardsEmpty => current.FlashcardsEmpty,
        var value when value == previous.FlashcardsReady => current.FlashcardsReady,
        var value when value == previous.FlashcardCreated => current.FlashcardCreated,
        var value when value == previous.InvalidFlashcard => current.InvalidFlashcard,
        var value when value == previous.FlashcardLimitReached => current.FlashcardLimitReached,
        var value when value == previous.FlashcardLessonMissing => current.FlashcardLessonMissing,
        var value when value == previous.FlashcardFailure => current.FlashcardFailure,
        var value when value == previous.FlashcardCancelled => current.FlashcardCancelled,
        var value when value == previous.WorkspaceMismatch => current.WorkspaceMismatch,
        _ => string.Empty
    };

    private static string ReprojectExerciseStatus(string status, LearningPathsCopy previous, LearningPathsCopy current) => status switch
    {
        var value when value == previous.ExercisesUnavailable => current.ExercisesUnavailable,
        var value when value == previous.ExercisesInactive => current.ExercisesInactive,
        var value when value == previous.ExercisesLoading => current.ExercisesLoading,
        var value when value == previous.ExercisesEmpty => current.ExercisesEmpty,
        var value when value == previous.ExercisesReady => current.ExercisesReady,
        var value when value == previous.ExerciseCreated => current.ExerciseCreated,
        var value when value == previous.InvalidExercise => current.InvalidExercise,
        var value when value == previous.ExerciseLimitReached => current.ExerciseLimitReached,
        var value when value == previous.ExerciseLessonMissing => current.ExerciseLessonMissing,
        var value when value == previous.ExerciseFailure => current.ExerciseFailure,
        var value when value == previous.ExerciseCancelled => current.ExerciseCancelled,
        var value when value == previous.WorkspaceMismatch => current.WorkspaceMismatch,
        _ => string.Empty
    };

    private static string ReprojectExerciseEditStatus(string status, LearningPathsCopy previous, LearningPathsCopy current) => status switch
    {
        var value when value == previous.ExerciseEditSaved => current.ExerciseEditSaved,
        var value when value == previous.ExerciseEditConflict => current.ExerciseEditConflict,
        var value when value == previous.ExerciseEditMissing => current.ExerciseEditMissing,
        var value when value == previous.ExerciseEditFailure => current.ExerciseEditFailure,
        var value when value == previous.ExerciseEditCancelled => current.ExerciseEditCancelled,
        var value when value == previous.InvalidExercise => current.InvalidExercise,
        var value when value == previous.WorkspaceMismatch => current.WorkspaceMismatch,
        _ => string.Empty
    };
}

internal enum LearningPathsPresentationState
{
    Loading,
    Empty,
    Ready,
    Created,
    Renamed,
    InvalidName,
    WorkspaceMismatch,
    Unavailable,
    UnexpectedFailure
}

internal enum LearningLessonsPresentationState
{
    Unavailable, Inactive, Loading, Empty, Ready, Created, Invalid, PathNotFound, WorkspaceMismatch, UnexpectedFailure
}
