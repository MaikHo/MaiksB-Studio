using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Localized list row for one immutable research experiment.</summary>
public sealed class ResearchExperimentListItem(ResearchExperiment experiment, string kindText) : ReactiveObject
{
    /// <summary>The last stored snapshot for this row.</summary>
    public ResearchExperiment Experiment { get; private set; } = experiment;
    /// <summary>Stored question shown in the list.</summary>
    public string Question => Experiment.Question;
    /// <summary>Localized experiment kind.</summary>
    public string KindText { get; private set; } = kindText;

    internal void Apply(ResearchExperiment updated)
    {
        Experiment = updated;
        this.RaisePropertyChanged(nameof(Experiment));
        this.RaisePropertyChanged(nameof(Question));
    }

    internal void Localize(string text)
    {
        KindText = text;
        this.RaisePropertyChanged(nameof(KindText));
    }
}

/// <summary>Localized choice for an explicitly selected experiment kind.</summary>
public sealed class ResearchExperimentKindOption(ResearchExperimentKind kind, string text) : ReactiveObject
{
    private string _text = text;
    /// <summary>Stable experiment kind.</summary>
    public ResearchExperimentKind Kind { get; } = kind;
    /// <summary>Current localized label, updated without replacing the selected option.</summary>
    public string Text { get => _text; internal set => this.RaiseAndSetIfChanged(ref _text, value); }
}
/// <summary>One explicitly selected presentation filter for the existing experiment list.</summary>
public sealed class ResearchExperimentKindFilterOption(ResearchExperimentKind? kind, string text) : ReactiveObject
{
    private string _text = text;
    /// <summary>Stable filter kind, or all kinds when null.</summary>
    public ResearchExperimentKind? Kind { get; } = kind;
    /// <summary>Current localized label, updated without replacing the selected option.</summary>
    public string Text { get => _text; internal set => this.RaiseAndSetIfChanged(ref _text, value); }
}
/// <summary>A one-based visible choice uniquely identified by an existing measure's position.</summary>
public sealed class ResearchExperimentMeasureChoice(int index, string label) : ReactiveObject
{
    private string _label = label;
    /// <summary>Zero-based identity used only for binding the selected persisted row.</summary>
    public int Index { get; } = index;
    /// <summary>Localized one-based position and saved measure text.</summary>
    public string Label { get => _label; internal set => this.RaiseAndSetIfChanged(ref _label, value); }
}
/// <summary>One explicitly selected single-experiment text format.</summary>
public enum ResearchExperimentExportFormat
{
    /// <summary>Markdown text.</summary>
    Markdown,
    /// <summary>JSON text.</summary>
    Json,
    /// <summary>CSV text.</summary>
    Csv,
    /// <summary>JSON schema version 2 including saved raw observations.</summary>
    JsonWithRawObservations
}
/// <summary>Localized selectable export format.</summary>
public sealed class ResearchExperimentExportOption(ResearchExperimentExportFormat format, string text) : ReactiveObject
{
    private string _text = text;
    /// <summary>Stable export format.</summary>
    public ResearchExperimentExportFormat Format { get; } = format;
    /// <summary>Current localized label, updated without replacing the selected option.</summary>
    public string Text { get => _text; internal set => this.RaiseAndSetIfChanged(ref _text, value); }
}

/// <summary>Manually creates, edits and reads experiments through the captured workspace capability.</summary>
public sealed class ResearchExperimentsViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly WorkspaceId _workspaceId;
    private readonly IWorkspaceResearchExperimentStore _store;
    private readonly ResearchExperimentOperations _operations;
    private IUiDispatcher? _uiDispatcher;
    private UiLanguage _language;
    private ResearchExperimentListItem? _selectedItem;
    private ResearchExperimentKind? _kindFilter;
    private ResearchExperimentsState _state = ResearchExperimentsState.Loading;
    private bool _isActive;
    private bool _isBusy;
    private int _operationAdmitted;
    internal WorkspaceOperationLifecycle? WindowOperations { get; init; }
    private bool _refreshRequiredBeforeCreate;
    private bool _requiresExplicitDraftUse;
    private ResearchExperimentKind? _newKind;
    private string _newQuestion = string.Empty, _newSetup = string.Empty, _newSoftwareVersion = string.Empty,
        _newDataVersion = string.Empty, _newReproductionSteps = string.Empty, _newSourceReferences = string.Empty,
        _newMeasureName = string.Empty, _newMeasureValue = string.Empty, _newMeasureUnit = string.Empty;
    private int _activation;
    private ResearchExperimentExportFormat _exportFormat;
    private string _exportText = string.Empty;
    private string _exportStatus = string.Empty;
    private int _exportGeneration;
    private string _questionDraft = string.Empty;
    private string _questionStatus = string.Empty;
    private int _editVersion;
    private bool _questionEditedSinceSelection;
    private string _rawObservationsDraft = string.Empty;
    private string _rawObservationsBaseline = string.Empty;
    private string _rawObservationsStatus = string.Empty;
    private int _rawObservationsVersion;
    private int _rawObservationsSelectionGeneration;
    private bool _rawObservationsEditedSinceSelection;
    private string _setupDraft = string.Empty;
    private string _setupStatus = string.Empty;
    private int _setupVersion;
    private bool _setupEditedSinceSelection;
    private string _reproductionStepsDraft = string.Empty;
    private string _reproductionStepsStatus = string.Empty;
    private int _reproductionStepsVersion;
    private bool _reproductionStepsEditedSinceSelection;
    private string _sourceReferencesDraft = string.Empty;
    private string _sourceReferencesStatus = string.Empty;
    private int _sourceReferencesVersion;
    private bool _sourceReferencesEditedSinceSelection;
    private string _softwareVersionDraft = string.Empty;
    private string _dataVersionDraft = string.Empty;
    private string _versionsStatus = string.Empty;
    private int _versionsRevision;
    private bool _softwareEditedSinceSelection;
    private bool _dataEditedSinceSelection;
    private bool _hasExplicitSelection;
    private bool _settingSelectionFromRefresh;
    private bool _suppressListSelectionReset;
    private int? _selectedMeasureIndex;
    private string _measureNameDraft = string.Empty, _measureValueDraft = string.Empty, _measureUnitDraft = string.Empty;
    private string _measureStatus = string.Empty;
    private string _appendMeasureNameDraft = string.Empty, _appendMeasureValueDraft = string.Empty, _appendMeasureUnitDraft = string.Empty;
    private string _appendMeasureStatus = string.Empty;
    private bool? _appendMeasureSucceeded;
    private int _appendMeasureRevision;
    private int _appendMeasureSelectionGeneration;
    private int _measureRevision;
    private int _measureSelectionGeneration;
    private ResearchExperimentMeasure[]? _measureBaseline;
    private string? _measureBaselineExperimentId;
    private readonly ObservableCollection<ResearchExperimentMeasureChoice> _measureChoices = [];

    /// <summary>Creates a panel bound to one workspace and its matching research capability.</summary>
    public ResearchExperimentsViewModel(WorkspaceId workspaceId, IWorkspaceResearchExperimentStore store,
        UiLanguage language = UiLanguage.Deutsch, ResearchExperimentOperations? operations = null)
    {
        if (string.IsNullOrWhiteSpace(workspaceId.Value)) throw new ArgumentException("A workspace identity is required.", nameof(workspaceId));
        _workspaceId = workspaceId;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _language = language;
        AvailableKinds = BuildKindOptions();
        AvailableKindFilters = BuildKindFilterOptions();
        AvailableExportFormats = [new(ResearchExperimentExportFormat.Markdown, Copy.Markdown),
            new(ResearchExperimentExportFormat.Json, Copy.Json), new(ResearchExperimentExportFormat.Csv, Copy.Csv),
            new(ResearchExperimentExportFormat.JsonWithRawObservations, Copy.JsonWithRawObservations)];
        _operations = operations ?? new ResearchExperimentOperations();
        RefreshCommand = ReactiveCommand.CreateFromTask(RunRefreshAsync, this.WhenAnyValue(owner => owner.CanRefresh));
        SaveQuestionCommand = ReactiveCommand.CreateFromTask(RunSaveQuestionAsync, this.WhenAnyValue(owner => owner.CanSaveQuestion));
        SaveRawObservationsCommand = ReactiveCommand.CreateFromTask(RunSaveRawObservationsAsync, this.WhenAnyValue(owner => owner.CanSaveRawObservations));
        SaveSetupCommand = ReactiveCommand.CreateFromTask(RunSaveSetupAsync, this.WhenAnyValue(owner => owner.CanSaveSetup));
        SaveReproductionStepsCommand = ReactiveCommand.CreateFromTask(RunSaveReproductionStepsAsync, this.WhenAnyValue(owner => owner.CanSaveReproductionSteps));
        SaveSourceReferencesCommand = ReactiveCommand.CreateFromTask(RunSaveSourceReferencesAsync, this.WhenAnyValue(owner => owner.CanSaveSourceReferences));
        SaveVersionsCommand = ReactiveCommand.CreateFromTask(RunSaveVersionsAsync, this.WhenAnyValue(owner => owner.CanSaveVersions));
        SaveMeasureCommand = ReactiveCommand.CreateFromTask(RunSaveMeasureAsync, this.WhenAnyValue(owner => owner.CanSaveMeasure));
        AppendMeasureCommand = ReactiveCommand.CreateFromTask(RunAppendMeasureAsync, this.WhenAnyValue(owner => owner.CanAppendMeasure));
        CreateCommand = ReactiveCommand.CreateFromTask(RunCreateAsync, this.WhenAnyValue(owner => owner.CanCreate));
        UseCurrentDraftCommand = ReactiveCommand.Create(UseCurrentDraft, this.WhenAnyValue(owner => owner.CanUseCurrentDraft));
        PrepareExportCommand = ReactiveCommand.CreateFromTask(RunPrepareExportAsync, this.WhenAnyValue(owner => owner.CanPrepareExport));
        CopyExportCommand = ReactiveCommand.CreateFromTask(RunCopyExportAsync, this.WhenAnyValue(owner => owner.CanCopyExport));
        this.WhenActivated(disposables =>
        {
            ResetDraft();
            KindFilter = null;
            _requiresExplicitDraftUse = false;
            _isActive = true;
            Interlocked.Increment(ref _activation);
            this.RaisePropertyChanged(nameof(IsActive));
            this.RaisePropertyChanged(nameof(CanSaveQuestion));
            this.RaisePropertyChanged(nameof(CanSaveRawObservations));
            this.RaisePropertyChanged(nameof(CanSaveSetup));
            this.RaisePropertyChanged(nameof(CanSaveReproductionSteps));
            this.RaisePropertyChanged(nameof(CanSaveSourceReferences));
            this.RaisePropertyChanged(nameof(CanSaveVersions));
            ResetMeasureEditor(clearStatus: true);
            ResetAppendMeasureEditor(clearStatus: true);
            this.RaisePropertyChanged(nameof(CanSaveMeasure));
            this.RaisePropertyChanged(nameof(CanRefresh));
            this.RaisePropertyChanged(nameof(CanCreate));
            this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
            Experiments.Clear();
            SelectedItem = null;
            SetState(ResearchExperimentsState.Loading);
            var lifetime = new CancellationTokenSource();
            ActiveToken = lifetime.Token;
            Disposable.Create(() =>
            {
                _isActive = false;
                Interlocked.Increment(ref _activation);
                InvalidateExport();
                lifetime.Cancel();
                lifetime.Dispose();
                this.RaisePropertyChanged(nameof(IsActive));
                this.RaisePropertyChanged(nameof(CanSaveQuestion));
                this.RaisePropertyChanged(nameof(CanSaveRawObservations));
                this.RaisePropertyChanged(nameof(CanSaveSetup));
                this.RaisePropertyChanged(nameof(CanSaveReproductionSteps));
                this.RaisePropertyChanged(nameof(CanSaveSourceReferences));
                this.RaisePropertyChanged(nameof(CanSaveVersions));
                ResetMeasureEditor(clearStatus: true);
                ResetAppendMeasureEditor(clearStatus: true);
                this.RaisePropertyChanged(nameof(CanSaveMeasure));
                this.RaisePropertyChanged(nameof(CanRefresh));
                this.RaisePropertyChanged(nameof(CanCreate));
                this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
            }).DisposeWith(disposables);

            if (IsBusy)
                this.WhenAnyValue(owner => owner.IsBusy).Where(busy => !busy).Take(1)
                    .Subscribe(_ => RefreshCommand.Execute(Unit.Default).Subscribe()).DisposeWith(disposables);
            else
                RefreshCommand.Execute(Unit.Default).Subscribe().DisposeWith(disposables);
        });
    }

    private CancellationToken ActiveToken { get; set; }
    /// <summary>ReactiveUI activation boundary owned by the view.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>Experiments read from the bound workspace.</summary>
    public ObservableCollection<ResearchExperimentListItem> Experiments { get; } = [];
    /// <summary>Experiments visible under the explicitly selected presentation filter.</summary>
    public ObservableCollection<ResearchExperimentListItem> VisibleExperiments { get; } = [];
    /// <summary>Localized filter choices for the existing list; null means all kinds.</summary>
    public IReadOnlyList<ResearchExperimentKindFilterOption> AvailableKindFilters { get; private set; }
    /// <summary>Current list presentation filter. Changing it never selects another experiment.</summary>
    public ResearchExperimentKind? KindFilter
    {
        get => _kindFilter;
        set
        {
            if (_kindFilter == value) return;
            _kindFilter = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(SelectedKindFilter));
            RebuildVisibleExperiments();
            if (SelectedItem is { } selected && !VisibleExperiments.Contains(selected)) SelectedItem = null;
            UpdateListState();
        }
    }
    /// <summary>Localized selected filter option used by the bound control.</summary>
    public ResearchExperimentKindFilterOption? SelectedKindFilter
    {
        get => AvailableKindFilters.FirstOrDefault(option => option.Kind == KindFilter);
        set => KindFilter = value?.Kind;
    }
    /// <summary>Reloads the stored experiment list.</summary>
    public ReactiveCommand<Unit, ResearchExperimentListResult> RefreshCommand { get; }
    /// <summary>Saves one manually entered experiment to the captured workspace capability.</summary>
    public ReactiveCommand<Unit, ResearchExperimentWriteResult?> CreateCommand { get; }
    /// <summary>Explicitly permits a new save after a confirmed or possibly effective previous attempt.</summary>
    public ReactiveCommand<Unit, Unit> UseCurrentDraftCommand { get; }
    /// <summary>Reads and prepares a preview for one currently selected stored experiment.</summary>
    public ReactiveCommand<Unit, Unit> PrepareExportCommand { get; }
    /// <summary>Raises a view-owned interaction for an explicit clipboard write.</summary>
    public ReactiveCommand<Unit, Unit> CopyExportCommand { get; }
    /// <summary>Saves exactly one explicitly selected existing measure.</summary>
    public ReactiveCommand<Unit, Unit> SaveMeasureCommand { get; }
    /// <summary>Appends exactly one new measure to the explicitly selected saved experiment.</summary>
    public ReactiveCommand<Unit, Unit> AppendMeasureCommand { get; }
    /// <summary>Localized one-based labels that distinguish even identical saved measure rows.</summary>
    public IReadOnlyList<ResearchExperimentMeasureChoice> MeasureChoices => _measureChoices;
    /// <summary>Index of the selected existing measure.</summary>
    public int? SelectedMeasureIndex
    {
        get => _selectedMeasureIndex;
        set
        {
            if (value < 0) value = null;
            if (_selectedMeasureIndex == value) return;
            _measureSelectionGeneration++;
            this.RaiseAndSetIfChanged(ref _selectedMeasureIndex, value);
            var measure = SelectedExperiment is { } experiment && value is { } index && index >= 0 && index < experiment.Measures.Count
                ? experiment.Measures[index] : null;
            _measureBaseline = measure is null ? null : SelectedExperiment!.Measures.ToArray();
            _measureBaselineExperimentId = measure is null ? null : SelectedExperiment!.Id;
            _measureNameDraft = measure?.Name ?? string.Empty;
            _measureValueDraft = measure?.Value ?? string.Empty;
            _measureUnitDraft = measure?.Unit ?? string.Empty;
            this.RaisePropertyChanged(nameof(MeasureNameDraft)); this.RaisePropertyChanged(nameof(MeasureValueDraft));
            this.RaisePropertyChanged(nameof(MeasureUnitDraft)); ResetMeasureFeedback();
        }
    }
    /// <summary>Exact name text for the selected measure.</summary>
    public string MeasureNameDraft { get => _measureNameDraft; set { if (_measureNameDraft == value) return; this.RaiseAndSetIfChanged(ref _measureNameDraft, value); ResetMeasureFeedback(); } }
    /// <summary>Exact value text for the selected measure.</summary>
    public string MeasureValueDraft { get => _measureValueDraft; set { if (_measureValueDraft == value) return; this.RaiseAndSetIfChanged(ref _measureValueDraft, value); ResetMeasureFeedback(); } }
    /// <summary>Optional exact unit text; an empty input is stored as null.</summary>
    public string MeasureUnitDraft { get => _measureUnitDraft; set { if (_measureUnitDraft == value) return; this.RaiseAndSetIfChanged(ref _measureUnitDraft, value); ResetMeasureFeedback(); } }
    /// <summary>Localized result of the explicit measure save.</summary>
    public string MeasureStatus { get => _measureStatus; private set => this.RaiseAndSetIfChanged(ref _measureStatus, value); }
    /// <summary>Whether the selected measure draft can be explicitly saved.</summary>
    public bool CanSaveMeasure => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is { } experiment &&
        SelectedMeasureIndex is { } index && index >= 0 && index < experiment.Measures.Count &&
        _measureBaseline is not null && _measureBaselineExperimentId == experiment.Id && _measureBaseline.SequenceEqual(experiment.Measures) &&
        !string.IsNullOrWhiteSpace(MeasureNameDraft) && !string.IsNullOrWhiteSpace(MeasureValueDraft) &&
        (string.IsNullOrEmpty(MeasureUnitDraft) || !string.IsNullOrWhiteSpace(MeasureUnitDraft)) &&
        new ResearchExperimentMeasure(MeasureNameDraft, MeasureValueDraft, string.IsNullOrEmpty(MeasureUnitDraft) ? null : MeasureUnitDraft) != experiment.Measures[index];

    /// <summary>Independent exact text fields for one new measure row.</summary>
    public string AppendMeasureNameDraft { get => _appendMeasureNameDraft; set { if (_appendMeasureNameDraft == value) return; this.RaiseAndSetIfChanged(ref _appendMeasureNameDraft, value); ResetAppendMeasureFeedback(); } }
    /// <summary>Independent exact value text for one new measure row.</summary>
    public string AppendMeasureValueDraft { get => _appendMeasureValueDraft; set { if (_appendMeasureValueDraft == value) return; this.RaiseAndSetIfChanged(ref _appendMeasureValueDraft, value); ResetAppendMeasureFeedback(); } }
    /// <summary>Optional exact unit text; an empty input is stored as null.</summary>
    public string AppendMeasureUnitDraft { get => _appendMeasureUnitDraft; set { if (_appendMeasureUnitDraft == value) return; this.RaiseAndSetIfChanged(ref _appendMeasureUnitDraft, value); ResetAppendMeasureFeedback(); } }
    /// <summary>Localized outcome of the explicit append action.</summary>
    public string AppendMeasureStatus { get => _appendMeasureStatus; private set => this.RaiseAndSetIfChanged(ref _appendMeasureStatus, value); }
    /// <summary>Whether the independent one-row append form is currently valid and actionable.</summary>
    public bool CanAppendMeasure => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is not null &&
        !string.IsNullOrWhiteSpace(AppendMeasureNameDraft) && !string.IsNullOrWhiteSpace(AppendMeasureValueDraft) &&
        (string.IsNullOrEmpty(AppendMeasureUnitDraft) || !string.IsNullOrWhiteSpace(AppendMeasureUnitDraft));

    private void ResetAppendMeasureFeedback()
    {
        _appendMeasureRevision++;
        _appendMeasureSucceeded = null;
        AppendMeasureStatus = string.Empty;
        this.RaisePropertyChanged(nameof(CanAppendMeasure));
    }

    private void ResetAppendMeasureEditor(bool clearStatus)
    {
        _appendMeasureSelectionGeneration++;
        _appendMeasureRevision++;
        _appendMeasureNameDraft = _appendMeasureValueDraft = _appendMeasureUnitDraft = string.Empty;
        this.RaisePropertyChanged(nameof(AppendMeasureNameDraft));
        this.RaisePropertyChanged(nameof(AppendMeasureValueDraft));
        this.RaisePropertyChanged(nameof(AppendMeasureUnitDraft));
        if (clearStatus) { _appendMeasureSucceeded = null; AppendMeasureStatus = string.Empty; }
        this.RaisePropertyChanged(nameof(CanAppendMeasure));
    }

    private void ResetMeasureFeedback()
    {
        _measureRevision++;
        MeasureStatus = string.Empty;
        this.RaisePropertyChanged(nameof(CanSaveMeasure));
    }

    private void ResetMeasureEditor(bool clearStatus)
    {
        _measureSelectionGeneration++;
        _measureRevision++;
        _selectedMeasureIndex = null;
        _measureBaseline = null;
        _measureBaselineExperimentId = null;
        _measureNameDraft = _measureValueDraft = _measureUnitDraft = string.Empty;
        this.RaisePropertyChanged(nameof(SelectedMeasureIndex));
        this.RaisePropertyChanged(nameof(MeasureNameDraft));
        this.RaisePropertyChanged(nameof(MeasureValueDraft));
        this.RaisePropertyChanged(nameof(MeasureUnitDraft));
        if (clearStatus) MeasureStatus = string.Empty;
        this.RaisePropertyChanged(nameof(CanSaveMeasure));
    }

    private void MarkMeasureConflict()
    {
        _measureBaseline = null;
        _measureBaselineExperimentId = null;
        _selectedMeasureIndex = null;
        this.RaisePropertyChanged(nameof(SelectedMeasureIndex));
        this.RaisePropertyChanged(nameof(CanSaveMeasure));
        MeasureStatus = Copy.MeasureConflict;
    }

    private void RefreshMeasureChoices()
    {
        var measures = SelectedExperiment?.Measures ?? Array.Empty<ResearchExperimentMeasure>();
        if (_measureChoices.Count != measures.Count)
        {
            _measureChoices.Clear();
            for (var index = 0; index < measures.Count; index++)
                _measureChoices.Add(new ResearchExperimentMeasureChoice(index, MeasureChoiceLabel(index, measures[index])));
            return;
        }
        for (var index = 0; index < measures.Count; index++)
            _measureChoices[index].Label = MeasureChoiceLabel(index, measures[index]);
    }

    private string MeasureChoiceLabel(int index, ResearchExperimentMeasure measure) => Language == UiLanguage.Deutsch
        ? $"Messgröße {index + 1}: {measure.Name} — {measure.Value}"
        : $"Measure {index + 1}: {measure.Name} — {measure.Value}";
    /// <summary>Clipboard boundary handled by the Avalonia view.</summary>
    public Interaction<string, bool> WriteClipboard { get; } = new();
    /// <summary>Localized export formats.</summary>
    public IReadOnlyList<ResearchExperimentExportOption> AvailableExportFormats { get; }
    /// <summary>Localized selected format option.</summary>
    public ResearchExperimentExportOption? SelectedExportFormat
    {
        get => AvailableExportFormats.First(option => option.Format == ExportFormat);
        set { if (value is not null) ExportFormat = value.Format; }
    }
    /// <summary>Selected format for the next single-experiment preview.</summary>
    public ResearchExperimentExportFormat ExportFormat
    {
        get => _exportFormat;
        set { if (_exportFormat == value) return; this.RaiseAndSetIfChanged(ref _exportFormat, value); InvalidateExport(); }
    }
    /// <summary>Unrendered, inert plain-text preview.</summary>
    public string ExportText => _exportText;
    /// <summary>Localized export/clipboard status.</summary>
    public string ExportStatus => _exportStatus;
    /// <summary>Whether an export may be prepared from the current selected stored row.</summary>
    public bool CanPrepareExport => IsActive && !IsBusy && HasMatchingWorkspace && _hasExplicitSelection && SelectedItem is not null;
    /// <summary>Whether the exact current preview may be copied by explicit user action.</summary>
    public bool CanCopyExport => IsActive && !IsBusy && HasMatchingWorkspace && _hasExplicitSelection && SelectedItem is not null && !string.IsNullOrEmpty(_exportText);
    /// <summary>Explicitly selectable kinds; no kind is selected initially.</summary>
    public IReadOnlyList<ResearchExperimentKindOption> AvailableKinds { get; private set; } = [];
    /// <summary>Whether an active matching panel may create an experiment.</summary>
    public bool CanCreate => IsActive && HasMatchingWorkspace && !IsBusy && !_refreshRequiredBeforeCreate && !_requiresExplicitDraftUse;
    /// <summary>Whether the retained form may be explicitly armed for another create attempt.</summary>
    public bool CanUseCurrentDraft => IsActive && !IsBusy && !_refreshRequiredBeforeCreate && _requiresExplicitDraftUse;
    /// <summary>Explicitly chosen kind; null means the user has not chosen one.</summary>
    public ResearchExperimentKind? NewKind
    {
        get => _newKind;
        set
        {
            if (_newKind == value) return;
            this.RaiseAndSetIfChanged(ref _newKind, value);
            this.RaisePropertyChanged(nameof(SelectedKindOption));
        }
    }
    /// <summary>Localized selector item corresponding to the explicitly chosen kind.</summary>
    public ResearchExperimentKindOption? SelectedKindOption
    {
        get => NewKind is { } kind ? AvailableKinds.FirstOrDefault(option => option.Kind == kind) : null;
        set => NewKind = value?.Kind;
    }
    /// <summary>Unsaved question belonging only to the current selection.</summary>
    public string QuestionDraft
    {
        get => _questionDraft;
        set
        {
            if (_questionDraft == value) return;
            _questionEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _questionDraft, value);
            ResetQuestionFeedback();
        }
    }
    /// <summary>Localized feedback for the current edit.</summary>
    public string QuestionStatus
    {
        get => _questionStatus;
        private set => this.RaiseAndSetIfChanged(ref _questionStatus, value);
    }
    /// <summary>Only a valid change in the active workspace can be submitted.</summary>
    public bool CanSaveQuestion => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is { } selected &&
        !string.IsNullOrWhiteSpace(QuestionDraft) && QuestionDraft != selected.Question;
    /// <summary>Submits the selected question explicitly within the current activation.</summary>
    public ReactiveCommand<Unit, Unit> SaveQuestionCommand { get; }

    /// <summary>Unsaved exact raw-observation text for the selected experiment.</summary>
    public string RawObservationsDraft
    {
        get => _rawObservationsDraft;
        set
        {
            if (_rawObservationsDraft == value) return;
            _rawObservationsEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _rawObservationsDraft, value);
            _rawObservationsVersion++;
            RawObservationsStatus = string.Empty;
            this.RaisePropertyChanged(nameof(CanSaveRawObservations));
        }
    }
    /// <summary>Localized save feedback for raw observations.</summary>
    public string RawObservationsStatus { get => _rawObservationsStatus; private set => this.RaiseAndSetIfChanged(ref _rawObservationsStatus, value); }
    /// <summary>Whether the exact changed observation draft may be saved or cleared.</summary>
    public bool CanSaveRawObservations => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is { } selected &&
        RawObservationsDraft.Length <= ResearchExperiment.MaximumRawObservationsLength &&
        string.Equals(_rawObservationsBaseline, selected.RawObservations, StringComparison.Ordinal) &&
        !string.Equals(RawObservationsDraft, _rawObservationsBaseline, StringComparison.Ordinal);
    /// <summary>Saves or explicitly clears raw observation text for the selected experiment.</summary>
    public ReactiveCommand<Unit, Unit> SaveRawObservationsCommand { get; }

    private void ResetQuestionFeedback()
    {
        _editVersion++;
        QuestionStatus = string.Empty;
        this.RaisePropertyChanged(nameof(CanSaveQuestion));
    }

    /// <summary>Unsaved setup belonging only to the current selection.</summary>
    public string SetupDraft
    {
        get => _setupDraft;
        set
        {
            if (_setupDraft == value) return;
            _setupEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _setupDraft, value);
            ResetSetupFeedback();
        }
    }
    /// <summary>Localized feedback for the current edit.</summary>
    public string SetupStatus
    {
        get => _setupStatus;
        private set => this.RaiseAndSetIfChanged(ref _setupStatus, value);
    }
    /// <summary>Only a valid change in the active workspace can be submitted.</summary>
    public bool CanSaveSetup => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is { } selected &&
        !string.IsNullOrWhiteSpace(SetupDraft) && SetupDraft != selected.Setup;
    /// <summary>Submits the selected setup explicitly within the current activation.</summary>
    public ReactiveCommand<Unit, Unit> SaveSetupCommand { get; }

    private void ResetSetupFeedback()
    {
        _setupVersion++;
        SetupStatus = string.Empty;
        this.RaisePropertyChanged(nameof(CanSaveSetup));
    }

    /// <summary>One reproduction step per line for the current selection.</summary>
    public string ReproductionStepsDraft
    {
        get => _reproductionStepsDraft;
        set
        {
            if (_reproductionStepsDraft == value) return;
            _reproductionStepsEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _reproductionStepsDraft, value);
            _reproductionStepsVersion++;
            ReproductionStepsStatus = string.Empty;
            this.RaisePropertyChanged(nameof(CanSaveReproductionSteps));
        }
    }
    /// <summary>Localized save feedback for reproduction steps.</summary>
    public string ReproductionStepsStatus
    {
        get => _reproductionStepsStatus;
        private set => this.RaiseAndSetIfChanged(ref _reproductionStepsStatus, value);
    }
    /// <summary>Explains when an older step contains line breaks the one-line-per-step editor cannot represent.</summary>
    public string ReproductionStepsEditNotice => SelectedExperiment is { } selected &&
        selected.ReproductionSteps.Any(step => step.Contains('\r') || step.Contains('\n'))
            ? Copy.ReproductionStepsEditUnavailable
            : string.Empty;
    /// <summary>Only a nonempty changed list in the active workspace can be saved.</summary>
    public bool CanSaveReproductionSteps => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is { } selected &&
        selected.ReproductionSteps.All(step => !step.Contains('\r') && !step.Contains('\n')) &&
        TryParseReproductionSteps(ReproductionStepsDraft, out var steps) && !steps.SequenceEqual(selected.ReproductionSteps);
    /// <summary>Explicitly saves the ordered reproduction steps for the selected experiment.</summary>
    public ReactiveCommand<Unit, Unit> SaveReproductionStepsCommand { get; }

    /// <summary>One manual source reference per line for the current selection.</summary>
    public string SourceReferencesDraft
    {
        get => _sourceReferencesDraft;
        set
        {
            if (_sourceReferencesDraft == value) return;
            _sourceReferencesEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _sourceReferencesDraft, value);
            _sourceReferencesVersion++;
            SourceReferencesStatus = string.Empty;
            this.RaisePropertyChanged(nameof(CanSaveSourceReferences));
        }
    }
    /// <summary>Localized save feedback for source references.</summary>
    public string SourceReferencesStatus { get => _sourceReferencesStatus; private set => this.RaiseAndSetIfChanged(ref _sourceReferencesStatus, value); }
    /// <summary>Explains when a stored reference contains line breaks the editor cannot represent.</summary>
    public string SourceReferencesEditNotice => SelectedExperiment is { } selected &&
        selected.SourceReferences.Any(reference => reference.Contains('\r') || reference.Contains('\n'))
            ? Copy.SourceReferencesEditUnavailable : string.Empty;
    /// <summary>Only a nonempty changed list in the active workspace can be saved.</summary>
    public bool CanSaveSourceReferences => IsActive && !IsBusy && HasMatchingWorkspace && SelectedExperiment is { } selected &&
        selected.SourceReferences.All(reference => !reference.Contains('\r') && !reference.Contains('\n')) &&
        TryParseSourceReferences(SourceReferencesDraft, out var references) && !references.SequenceEqual(selected.SourceReferences);
    /// <summary>Explicitly saves the ordered manual source references for the selected experiment.</summary>
    public ReactiveCommand<Unit, Unit> SaveSourceReferencesCommand { get; }

    private static bool TryParseSourceReferences(string text, out string[] references)
    {
        references = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n', StringSplitOptions.None);
        return references.Length > 0 && references.All(reference => !string.IsNullOrWhiteSpace(reference));
    }

    private static bool TryParseReproductionSteps(string text, out string[] steps)
    {
        steps = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n', StringSplitOptions.None);
        return steps.Length > 0 && steps.All(step => !string.IsNullOrWhiteSpace(step));
    }

    /// <summary>Unsaved software version for the selected experiment.</summary>
    public string SoftwareVersionDraft
    {
        get => _softwareVersionDraft;
        set
        {
            if (_softwareVersionDraft == value) return;
            _softwareEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _softwareVersionDraft, value);
            ResetVersionsFeedback();
        }
    }

    /// <summary>Unsaved data version for the selected experiment.</summary>
    public string DataVersionDraft
    {
        get => _dataVersionDraft;
        set
        {
            if (_dataVersionDraft == value) return;
            _dataEditedSinceSelection = true;
            this.RaiseAndSetIfChanged(ref _dataVersionDraft, value);
            ResetVersionsFeedback();
        }
    }

    /// <summary>Feedback for the submitted pair.</summary>
    public string VersionsStatus
    {
        get => _versionsStatus;
        private set => this.RaiseAndSetIfChanged(ref _versionsStatus, value);
    }

    /// <summary>Both versions must be present and at least one must have changed.</summary>
    public bool CanSaveVersions => IsActive && !IsBusy && HasMatchingWorkspace &&
        SelectedItem is { } row && Experiments.Contains(row) &&
        !string.IsNullOrWhiteSpace(SoftwareVersionDraft) && !string.IsNullOrWhiteSpace(DataVersionDraft) &&
        (SoftwareVersionDraft != row.Experiment.SoftwareVersion || DataVersionDraft != row.Experiment.DataVersion);

    /// <summary>Explicitly saves both versions together.</summary>
    public ReactiveCommand<Unit, Unit> SaveVersionsCommand { get; }

    private void ResetVersionsFeedback()
    {
        _versionsRevision++;
        VersionsStatus = string.Empty;
        this.RaisePropertyChanged(nameof(CanSaveVersions));
    }

    /// <summary>Manually entered research question.</summary>
    public string NewQuestion { get => _newQuestion; set => this.RaiseAndSetIfChanged(ref _newQuestion, value); }
    /// <summary>Manually entered experiment setup.</summary>
    public string NewSetup { get => _newSetup; set => this.RaiseAndSetIfChanged(ref _newSetup, value); }
    /// <summary>Manually entered software version or state.</summary>
    public string NewSoftwareVersion { get => _newSoftwareVersion; set => this.RaiseAndSetIfChanged(ref _newSoftwareVersion, value); }
    /// <summary>Manually entered data version or state.</summary>
    public string NewDataVersion { get => _newDataVersion; set => this.RaiseAndSetIfChanged(ref _newDataVersion, value); }
    /// <summary>Ordered reproduction steps entered one per line.</summary>
    public string NewReproductionSteps { get => _newReproductionSteps; set => this.RaiseAndSetIfChanged(ref _newReproductionSteps, value); }
    /// <summary>Ordered source references entered one per line.</summary>
    public string NewSourceReferences { get => _newSourceReferences; set => this.RaiseAndSetIfChanged(ref _newSourceReferences, value); }
    /// <summary>Manually entered measure name.</summary>
    public string NewMeasureName { get => _newMeasureName; set => this.RaiseAndSetIfChanged(ref _newMeasureName, value); }
    /// <summary>Manually entered measure value.</summary>
    public string NewMeasureValue { get => _newMeasureValue; set => this.RaiseAndSetIfChanged(ref _newMeasureValue, value); }
    /// <summary>Optional manually entered measure unit.</summary>
    public string NewMeasureUnit { get => _newMeasureUnit; set => this.RaiseAndSetIfChanged(ref _newMeasureUnit, value); }
    /// <summary>Localized panel labels and status messages.</summary>
    public ResearchExperimentsCopy Copy => ResearchExperimentsCopy.For(_language);
    /// <summary>Whether this view model is currently active.</summary>
    public bool IsActive => _isActive;
    /// <summary>Whether a list operation is in progress.</summary>
    public bool IsBusy => _isBusy;
    /// <summary>Whether an admitted store operation still owns this editor, including time before UI busy publication.</summary>
    internal bool HasPendingOperation => Volatile.Read(ref _operationAdmitted) != 0;
    /// <summary>Whether the captured workspace and store capability match.</summary>
    public bool HasMatchingWorkspace => string.Equals(_workspaceId.Value, _store.WorkspaceId, StringComparison.Ordinal);
    /// <summary>Whether the active panel can reload.</summary>
    public bool CanRefresh => IsActive && !IsBusy;
    /// <summary>Current safe status text.</summary>
    public string Status => _state switch
    {
        ResearchExperimentsState.Loading => Copy.Loading,
        ResearchExperimentsState.Empty => Copy.Empty,
        ResearchExperimentsState.FilterNoMatches => Copy.FilterNoMatches,
        ResearchExperimentsState.Ready => Copy.Ready,
        ResearchExperimentsState.Created => Copy.Created,
        ResearchExperimentsState.InvalidInput => Copy.InvalidInput,
        ResearchExperimentsState.OutcomeUnknown => Copy.OutcomeUnknown,
        ResearchExperimentsState.OutcomeUnknownRefreshed => Copy.OutcomeUnknownRefreshed,
        ResearchExperimentsState.CreateFailure => Copy.CreateFailure,
        ResearchExperimentsState.Unavailable => Copy.Unavailable,
        _ => Copy.UnexpectedFailure
    };
    /// <summary>The selected experiment whose fields are displayed as inert text.</summary>
    public ResearchExperiment? SelectedExperiment => _selectedItem?.Experiment;
    /// <summary>Selected list row; selecting it reveals its original experiment.</summary>
    public ResearchExperimentListItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (_suppressListSelectionReset && value is null) return;
            if (ReferenceEquals(_selectedItem, value)) return;
            if (!_settingSelectionFromRefresh) _hasExplicitSelection = value is not null;
            this.RaiseAndSetIfChanged(ref _selectedItem, value);
            _questionEditedSinceSelection = false;
            _questionDraft = value?.Question ?? string.Empty;
            this.RaisePropertyChanged(nameof(QuestionDraft));
            ResetQuestionFeedback();
            _rawObservationsEditedSinceSelection = false;
            _rawObservationsSelectionGeneration++;
            _rawObservationsBaseline = _rawObservationsDraft = value?.Experiment.RawObservations ?? string.Empty;
            this.RaisePropertyChanged(nameof(RawObservationsDraft));
            _rawObservationsVersion++;
            RawObservationsStatus = string.Empty;
            this.RaisePropertyChanged(nameof(CanSaveRawObservations));
            _setupEditedSinceSelection = false;
            _setupDraft = value?.Experiment.Setup ?? string.Empty;
            this.RaisePropertyChanged(nameof(SetupDraft));
            ResetSetupFeedback();
            _reproductionStepsEditedSinceSelection = false;
            _reproductionStepsDraft = value is null ? string.Empty : string.Join("\n", value.Experiment.ReproductionSteps);
            this.RaisePropertyChanged(nameof(ReproductionStepsDraft));
            _reproductionStepsVersion++;
            ReproductionStepsStatus = string.Empty;
            this.RaisePropertyChanged(nameof(CanSaveReproductionSteps));
            this.RaisePropertyChanged(nameof(ReproductionStepsEditNotice));
            _sourceReferencesEditedSinceSelection = false;
            _sourceReferencesDraft = value is null ? string.Empty : string.Join("\n", value.Experiment.SourceReferences);
            this.RaisePropertyChanged(nameof(SourceReferencesDraft));
            _sourceReferencesVersion++;
            SourceReferencesStatus = string.Empty;
            this.RaisePropertyChanged(nameof(CanSaveSourceReferences));
            this.RaisePropertyChanged(nameof(SourceReferencesEditNotice));
            _softwareEditedSinceSelection = _dataEditedSinceSelection = false;
            _softwareVersionDraft = value?.Experiment.SoftwareVersion ?? string.Empty;
            _dataVersionDraft = value?.Experiment.DataVersion ?? string.Empty;
            this.RaisePropertyChanged(nameof(SoftwareVersionDraft));
            this.RaisePropertyChanged(nameof(DataVersionDraft));
            ResetVersionsFeedback();
            this.RaisePropertyChanged(nameof(SelectedExperiment));
            ResetMeasureEditor(clearStatus: true);
            ResetAppendMeasureEditor(clearStatus: true);
            RefreshMeasureChoices();
            this.RaisePropertyChanged(nameof(ReproductionStepsEditNotice));
            this.RaisePropertyChanged(nameof(SourceReferencesEditNotice));
            this.RaisePropertyChanged(nameof(SelectedKindText));
            this.RaisePropertyChanged(nameof(CanCreate));
            this.RaisePropertyChanged(nameof(CanAppendMeasure));
            InvalidateExport();
        }
    }
    /// <summary>Localized kind of the selected experiment.</summary>
    public string SelectedKindText => SelectedItem?.KindText ?? string.Empty;
    /// <summary>Selected language for panel labels.</summary>
    public UiLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            this.RaiseAndSetIfChanged(ref _language, value);
            this.RaisePropertyChanged(nameof(Copy));
            // Localize existing selector objects. Replacing ItemsSource would transiently clear
            // selection in the real ComboBox and could reset the user's filter or unsubmitted kind.
            foreach (var option in AvailableExportFormats)
                option.Text = option.Format switch
                {
                    ResearchExperimentExportFormat.Markdown => Copy.Markdown,
                    ResearchExperimentExportFormat.Json => Copy.Json,
                    ResearchExperimentExportFormat.Csv => Copy.Csv,
                    ResearchExperimentExportFormat.JsonWithRawObservations => Copy.JsonWithRawObservations,
                    _ => throw new ArgumentOutOfRangeException(nameof(option.Format))
                };
            RefreshMeasureChoices();
            foreach (var option in AvailableKinds) option.Text = KindLabel(option.Kind);
            foreach (var option in AvailableKindFilters) option.Text = option.Kind is { } kind ? KindLabel(kind) : Copy.FilterAll;
            this.RaisePropertyChanged(nameof(Status));
            this.RaisePropertyChanged(nameof(ReproductionStepsEditNotice));
            this.RaisePropertyChanged(nameof(SourceReferencesEditNotice));
            QuestionStatus = string.Empty;
            SetupStatus = string.Empty;
            VersionsStatus = string.Empty;
            if (_appendMeasureSucceeded is { } appendSucceeded)
                AppendMeasureStatus = appendSucceeded ? Copy.AppendMeasureSaved : Copy.AppendMeasureFailure;
            foreach (var row in Experiments) row.Localize(KindLabel(row.Experiment.Kind));
            UpdateListState();
            this.RaisePropertyChanged(nameof(SelectedKindText));
        }
    }

    /// <summary>Attaches the view-owned Avalonia dispatcher before activation.</summary>
    internal void AttachDispatcher(IUiDispatcher dispatcher) =>
        _uiDispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    /// <summary>Accepts an explicit user gesture on the currently displayed selected row.</summary>
    internal void MarkSelectionExplicitly() { if (SelectedItem is null) return; _hasExplicitSelection = true; this.RaisePropertyChanged(nameof(CanPrepareExport)); }

    private async Task<ResearchExperimentListResult> RunRefreshAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        if (!TryAdmit(generation, linked.Token))
            return new ResearchExperimentListResult(ResearchExperimentOperationStatus.NotFound, []);
        try
        {
            await DispatchAsync(InvalidateExport).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            await DispatchAsync(() => { if (IsCurrent(generation)) SetBusy(true); }).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            var result = await _operations.ListAsync(_workspaceId, _store, linked.Token).ConfigureAwait(false);
            await DispatchAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                Apply(result);
                if (_refreshRequiredBeforeCreate && result.Status == ResearchExperimentOperationStatus.Completed)
                {
                    _refreshRequiredBeforeCreate = false;
                    this.RaisePropertyChanged(nameof(CanCreate));
                    this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
                    SetState(ResearchExperimentsState.OutcomeUnknownRefreshed);
                }
            }).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return new ResearchExperimentListResult(ResearchExperimentOperationStatus.NotFound, []);
        }
        catch (Exception)
        {
            try { await DispatchAsync(() => { if (IsCurrent(generation)) SetState(ResearchExperimentsState.UnexpectedFailure); }).ConfigureAwait(false); }
            catch (Exception) { /* A failing dispatcher must not expose details or flow into an untagged command. */ }
            return new ResearchExperimentListResult(ResearchExperimentOperationStatus.NotFound, []);
        }
        finally
        {
            await FinishOperationAsync(false);
        }
    }

    private Task RunSaveQuestionAsync(CancellationToken token)
    {
        if (!CanSaveQuestion) return Task.CompletedTask;
        var draft = QuestionDraft;
        var revision = _editVersion;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateQuestionAsync(_workspaceId, _store, id, draft, ct),
            updated => updated.Question == draft,
            success =>
            {
                if (revision == _editVersion)
                    QuestionStatus = success switch { true => Copy.QuestionSaved, false => Copy.QuestionFailure, null => string.Empty };
            });
    }

    private Task RunSaveRawObservationsAsync(CancellationToken token)
    {
        if (!CanSaveRawObservations || SelectedExperiment is not { } selected) return Task.CompletedTask;
        var draft = RawObservationsDraft;
        var expected = _rawObservationsBaseline;
        var revision = _rawObservationsVersion;
        var selectionGeneration = _rawObservationsSelectionGeneration;
        var selectedItem = SelectedItem;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateRawObservationsAsync(_workspaceId, _store, id, expected, draft, ct),
            updated => updated.RawObservations == draft,
            success =>
            {
                if (revision == _rawObservationsVersion)
                    RawObservationsStatus = success switch { true => Copy.RawObservationsSaved, false => Copy.RawObservationsFailure, null => string.Empty };
            },
            canApplyOutcome: () => selectionGeneration == _rawObservationsSelectionGeneration &&
                ReferenceEquals(SelectedItem, selectedItem),
            afterApply: updated =>
            {
                if (selectionGeneration != _rawObservationsSelectionGeneration || !ReferenceEquals(SelectedItem, selectedItem))
                    return;
                _rawObservationsBaseline = updated.RawObservations;
                if (revision == _rawObservationsVersion && _rawObservationsDraft == updated.RawObservations)
                    _rawObservationsEditedSinceSelection = false;
            });
    }

    private Task RunSaveSetupAsync(CancellationToken token)
    {
        if (!CanSaveSetup) return Task.CompletedTask;
        var draft = SetupDraft;
        var revision = _setupVersion;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateSetupAsync(_workspaceId, _store, id, draft, ct),
            updated => updated.Setup == draft,
            success =>
            {
                if (revision == _setupVersion)
                    SetupStatus = success switch { true => Copy.SetupSaved, false => Copy.SetupFailure, null => string.Empty };
            });
    }

    private Task RunSaveReproductionStepsAsync(CancellationToken token)
    {
        if (!CanSaveReproductionSteps || !TryParseReproductionSteps(ReproductionStepsDraft, out var steps)) return Task.CompletedTask;
        var revision = _reproductionStepsVersion;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateReproductionStepsAsync(_workspaceId, _store, id, steps, ct),
            updated => updated.ReproductionSteps.SequenceEqual(steps),
            success =>
            {
                if (revision == _reproductionStepsVersion)
                    ReproductionStepsStatus = success switch { true => Copy.ReproductionStepsSaved, false => Copy.ReproductionStepsFailure, null => string.Empty };
            });
    }

    private Task RunSaveSourceReferencesAsync(CancellationToken token)
    {
        if (!CanSaveSourceReferences || !TryParseSourceReferences(SourceReferencesDraft, out var references)) return Task.CompletedTask;
        var revision = _sourceReferencesVersion;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateSourceReferencesAsync(_workspaceId, _store, id, references, ct),
            updated => updated.SourceReferences.SequenceEqual(references),
            success =>
            {
                if (revision == _sourceReferencesVersion)
                    SourceReferencesStatus = success switch { true => Copy.SourceReferencesSaved, false => Copy.SourceReferencesFailure, null => string.Empty };
            });
    }

    private Task RunSaveVersionsAsync(CancellationToken token)
    {
        if (!CanSaveVersions) return Task.CompletedTask;
        var (software, data) = (SoftwareVersionDraft, DataVersionDraft);
        var revision = _versionsRevision;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateVersionsAsync(_workspaceId, _store, id, software, data, ct),
            updated => updated.SoftwareVersion == software && updated.DataVersion == data,
            success =>
            {
                if (revision == _versionsRevision)
                    VersionsStatus = success switch { true => Copy.VersionsSaved, false => Copy.VersionsFailure, null => string.Empty };
            });
    }

    private Task RunSaveMeasureAsync(CancellationToken token)
    {
        if (!CanSaveMeasure || SelectedItem is not { } row || SelectedMeasureIndex is not { } index) return Task.CompletedTask;
        var expected = _measureBaseline?.ToArray();
        if (expected is null || _measureBaselineExperimentId != row.Experiment.Id) return Task.CompletedTask;
        var measure = new ResearchExperimentMeasure(MeasureNameDraft, MeasureValueDraft,
            string.IsNullOrEmpty(MeasureUnitDraft) ? null : MeasureUnitDraft);
        var revision = _measureRevision;
        var selectionGeneration = _measureSelectionGeneration;
        return RunSaveAsync(token,
            (id, ct) => _operations.UpdateMeasureAsync(_workspaceId, _store, id, index, expected, measure, ct),
            updated => updated.Measures.Count == expected.Length && updated.Measures[index] == measure &&
                updated.Measures.Where((_, position) => position != index).SequenceEqual(expected.Where((_, position) => position != index)),
            success =>
            {
                if (selectionGeneration != _measureSelectionGeneration || !ReferenceEquals(SelectedItem, row)) return;
                if (revision != _measureRevision)
                {
                    if (success == false || SelectedExperiment is { } current && !expected.SequenceEqual(current.Measures))
                        MarkMeasureConflict();
                    return;
                }
                if (success == true)
                {
                    _measureBaseline = null;
                    _measureBaselineExperimentId = null;
                    SelectedMeasureIndex = null;
                    SelectedMeasureIndex = index;
                    MeasureStatus = Copy.MeasureSaved;
                }
                else if (success == false) MarkMeasureConflict();
                else MeasureStatus = string.Empty;
            }, preserveMeasureSelection: () => selectionGeneration == _measureSelectionGeneration &&
                ReferenceEquals(SelectedItem, row) && SelectedMeasureIndex == index);
    }

    private Task RunAppendMeasureAsync(CancellationToken token)
    {
        if (!CanAppendMeasure || SelectedItem is not { } row) return Task.CompletedTask;
        var expected = row.Experiment.Measures.ToArray();
        var measure = new ResearchExperimentMeasure(AppendMeasureNameDraft, AppendMeasureValueDraft,
            string.IsNullOrEmpty(AppendMeasureUnitDraft) ? null : AppendMeasureUnitDraft);
        var revision = _appendMeasureRevision;
        var selectionGeneration = _appendMeasureSelectionGeneration;
        return RunSaveAsync(token,
            (id, ct) => _operations.AppendMeasureAsync(_workspaceId, _store, id, expected, measure, ct),
            updated => updated.Measures.Count == expected.Length + 1 &&
                updated.Measures.Take(expected.Length).SequenceEqual(expected) && updated.Measures[^1] == measure,
            success =>
            {
                if (selectionGeneration != _appendMeasureSelectionGeneration || !ReferenceEquals(SelectedItem, row)) return;
                if (revision != _appendMeasureRevision) return;
                if (success == true)
                {
                    _appendMeasureNameDraft = _appendMeasureValueDraft = _appendMeasureUnitDraft = string.Empty;
                    this.RaisePropertyChanged(nameof(AppendMeasureNameDraft));
                    this.RaisePropertyChanged(nameof(AppendMeasureValueDraft));
                    this.RaisePropertyChanged(nameof(AppendMeasureUnitDraft));
                    _appendMeasureRevision++;
                    _appendMeasureSucceeded = true;
                    AppendMeasureStatus = Copy.AppendMeasureSaved;
                }
                else if (success == false) { _appendMeasureSucceeded = false; AppendMeasureStatus = Copy.AppendMeasureFailure; }
                else { _appendMeasureSucceeded = null; AppendMeasureStatus = string.Empty; }
                this.RaisePropertyChanged(nameof(CanAppendMeasure));
            });
    }

    private async Task RunSaveAsync(CancellationToken commandToken,
        Func<string, CancellationToken, Task<ResearchExperimentWriteResult>> save,
        Func<ResearchExperiment, bool> confirmsDraft, Action<bool?> feedback,
        Func<bool>? preserveMeasureSelection = null, Func<bool>? canApplyOutcome = null,
        Action<ResearchExperiment>? afterApply = null)
    {
        var generation = Volatile.Read(ref _activation);
        if (SelectedItem is not { } row) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        using var write = WindowOperations?.TryBeginShutdownProtectedOperation();
        if (WindowOperations is not null && write is null) return;
        if (!TryAdmit(generation, linked.Token)) return;
        try
        {
            SetBusy(true);
            feedback(null);
            InvalidateExport();
            var result = await save(row.Experiment.Id, linked.Token).ConfigureAwait(false);
            await DispatchAsync(() =>
            {
                if (!IsCurrent(generation) || linked.IsCancellationRequested) return;
                if (canApplyOutcome is not null && !canApplyOutcome()) return;
                if (!HasMatchingWorkspace || result.Status != ResearchExperimentOperationStatus.Completed ||
                    result.Experiment is not { } updated || updated.Id != row.Experiment.Id || !confirmsDraft(updated))
                {
                    feedback(false);
                    return;
                }

                row.Apply(updated);
                if (!ReferenceEquals(SelectedItem, row)) return;
                afterApply?.Invoke(updated);
                if (!(preserveMeasureSelection?.Invoke() ?? false) && _measureBaseline is not null && _measureBaselineExperimentId == updated.Id &&
                    !_measureBaseline.SequenceEqual(updated.Measures))
                    MarkMeasureConflict();
                this.RaisePropertyChanged(nameof(SelectedExperiment));
                RefreshMeasureChoices();
                this.RaisePropertyChanged(nameof(CanSaveMeasure));
                this.RaisePropertyChanged(nameof(CanAppendMeasure));
                this.RaisePropertyChanged(nameof(ReproductionStepsEditNotice));
                this.RaisePropertyChanged(nameof(SourceReferencesEditNotice));

                // Returning to this row reloads its old snapshot. Only follow the save if no new input followed.
                if (!_setupEditedSinceSelection)
                    this.RaiseAndSetIfChanged(ref _setupDraft, updated.Setup, nameof(SetupDraft));
                if (!_reproductionStepsEditedSinceSelection)
                    this.RaiseAndSetIfChanged(ref _reproductionStepsDraft, string.Join("\n", updated.ReproductionSteps), nameof(ReproductionStepsDraft));
                if (!_sourceReferencesEditedSinceSelection)
                    this.RaiseAndSetIfChanged(ref _sourceReferencesDraft, string.Join("\n", updated.SourceReferences), nameof(SourceReferencesDraft));
                if (!_questionEditedSinceSelection)
                    this.RaiseAndSetIfChanged(ref _questionDraft, updated.Question, nameof(QuestionDraft));
                if (!_rawObservationsEditedSinceSelection)
                {
                    _rawObservationsBaseline = updated.RawObservations;
                    this.RaiseAndSetIfChanged(ref _rawObservationsDraft, updated.RawObservations, nameof(RawObservationsDraft));
                    RawObservationsStatus = string.Empty;
                }
                else if (!string.Equals(updated.RawObservations, _rawObservationsBaseline, StringComparison.Ordinal))
                {
                    RawObservationsStatus = Copy.RawObservationsConflict;
                }
                this.RaisePropertyChanged(nameof(CanSaveRawObservations));
                if (!_softwareEditedSinceSelection)
                    this.RaiseAndSetIfChanged(ref _softwareVersionDraft, updated.SoftwareVersion, nameof(SoftwareVersionDraft));
                if (!_dataEditedSinceSelection)
                    this.RaiseAndSetIfChanged(ref _dataVersionDraft, updated.DataVersion, nameof(DataVersionDraft));
                feedback(true);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (Exception)
        {
            try
            {
                await DispatchAsync(() =>
                {
                    if (IsCurrent(generation)) feedback(false);
                }).ConfigureAwait(false);
            }
            catch (Exception) { /* Dispatcher unavailable during teardown. */ }
        }
        finally { await FinishOperationAsync(false); }
    }

    private async Task RunPrepareExportAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        var row = SelectedItem;
        var format = ExportFormat;
        if (row is null || !CanPrepareExport) return;
        InvalidateExport();
        var exportGeneration = Volatile.Read(ref _exportGeneration);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        if (!TryAdmit(generation, linked.Token)) return;
        try
        {
            await DispatchAsync(() => { if (IsCurrent(generation)) SetBusy(true); }).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            var result = await _operations.GetAsync(_workspaceId, _store, row.Experiment.Id, linked.Token).ConfigureAwait(false);
            await DispatchAsync(() =>
            {
                if (!IsCurrentExport(generation, exportGeneration, row, format)) return;
                if (result.Status != ResearchExperimentOperationStatus.Completed || result.Experiment is null ||
                    !string.Equals(result.Experiment.Id, row.Experiment.Id, StringComparison.Ordinal) || !HasMatchingWorkspace)
                { SetExportStatus(Copy.ExportUnavailable); return; }
                _exportText = format switch
                {
                    ResearchExperimentExportFormat.Markdown => ResearchExperimentMarkdown.Render(result.Experiment),
                    ResearchExperimentExportFormat.Json => ResearchExperimentJson.Export([result.Experiment]),
                    ResearchExperimentExportFormat.JsonWithRawObservations =>
                        ResearchExperimentJson.ExportWithRawObservations([result.Experiment]),
                    ResearchExperimentExportFormat.Csv => ResearchExperimentCsv.Export([result.Experiment]),
                    _ => string.Empty
                };
                this.RaisePropertyChanged(nameof(ExportText));
                this.RaisePropertyChanged(nameof(CanCopyExport));
                SetExportStatus(string.IsNullOrEmpty(_exportText) ? Copy.ExportUnavailable : Copy.ExportReady);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (Exception)
        {
            try
            {
                await DispatchAsync(() =>
                {
                    if (!IsCurrentExport(generation, exportGeneration, row, format)) return;
                    InvalidateExport();
                    SetExportStatus(Copy.ExportUnavailable);
                }).ConfigureAwait(false);
            }
            catch (Exception) { }
        }
        finally { await FinishOperationAsync(false); }
    }

    private async Task RunCopyExportAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        var exportGeneration = Volatile.Read(ref _exportGeneration);
        var text = ExportText;
        if (!CanCopyExport || string.IsNullOrEmpty(text)) return;
        try
        {
            var copied = await WriteClipboard.Handle(text);
            if (IsCurrent(generation) && exportGeneration == Volatile.Read(ref _exportGeneration) && CanCopyExport)
                SetExportStatus(copied ? Copy.ClipboardCopied : Copy.ClipboardUnavailable);
        }
        catch (Exception)
        {
            if (IsCurrent(generation) && exportGeneration == Volatile.Read(ref _exportGeneration))
                SetExportStatus(Copy.ClipboardUnavailable);
        }
    }

    private void InvalidateExport()
    {
        Interlocked.Increment(ref _exportGeneration);
        _exportText = string.Empty;
        this.RaisePropertyChanged(nameof(ExportText));
        this.RaisePropertyChanged(nameof(CanPrepareExport));
        this.RaisePropertyChanged(nameof(CanCopyExport));
        this.RaisePropertyChanged(nameof(SelectedExportFormat));
        SetExportStatus(string.Empty);
    }

    private void SetExportStatus(string value)
    {
        if (_exportStatus == value) return;
        _exportStatus = value;
        this.RaisePropertyChanged(nameof(ExportStatus));
    }

    private bool IsCurrentExport(int activation, int exportGeneration, ResearchExperimentListItem row,
        ResearchExperimentExportFormat format) => IsCurrent(activation) &&
        exportGeneration == Volatile.Read(ref _exportGeneration) && ReferenceEquals(SelectedItem, row) &&
        ExportFormat == format && HasMatchingWorkspace;

    private async Task<ResearchExperimentWriteResult?> RunCreateAsync(CancellationToken commandToken)
    {
        var generation = Volatile.Read(ref _activation);
        if (!CanCreate || commandToken.IsCancellationRequested || !IsCurrent(generation)) return null;
        if (NewKind is not { } kind || !ResearchExperiment.TryCreate(kind, NewQuestion, NewSetup,
                NewSoftwareVersion, NewDataVersion, SplitLines(NewReproductionSteps), SplitLines(NewSourceReferences),
                [new ResearchExperimentMeasure(NewMeasureName, NewMeasureValue,
                    NewMeasureUnit.Length == 0 ? null : NewMeasureUnit)], out var experiment))
        {
            await DispatchAsync(() => { if (IsCurrent(generation)) SetState(ResearchExperimentsState.InvalidInput); });
            return null;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, ActiveToken);
        using var write = WindowOperations?.TryBeginShutdownProtectedOperation();
        if (WindowOperations is not null && write is null) return null;
        if (!TryAdmit(generation, linked.Token)) return null;
        var storeCallStarted = false;
        var resultPresented = false;
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            await DispatchAsync(() => { if (IsCurrent(generation)) SetBusy(true); }).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            storeCallStarted = true;
            var result = await _operations.CreateAsync(_workspaceId, _store, experiment!, linked.Token).ConfigureAwait(false);
            await DispatchAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                if (result.Status != ResearchExperimentOperationStatus.Completed || result.Experiment is null)
                { SetState(ResearchExperimentsState.Unavailable); return; }
                var row = ToListItem(result.Experiment);
                Experiments.Insert(0, row);
                RebuildVisibleExperiments();
                if (VisibleExperiments.Contains(row))
                {
                    SelectedItem = row;
                    _hasExplicitSelection = true;
                }
                _requiresExplicitDraftUse = true;
                this.RaisePropertyChanged(nameof(CanCreate));
                this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
                SetState(ResearchExperimentsState.Created);
                resultPresented = true;
            }).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            if (storeCallStarted) await MarkCreateOutcomeUnknownAsync(generation);
            return null;
        }
        catch (Exception)
        {
            if (storeCallStarted) await MarkCreateOutcomeUnknownAsync(generation);
            else
                try { await DispatchAsync(() => { if (IsCurrent(generation)) SetState(ResearchExperimentsState.CreateFailure); }).ConfigureAwait(false); }
                catch (Exception) { }
            return null;
        }
        finally
        {
            await FinishOperationAsync(storeCallStarted && !resultPresented);
        }
    }

    private async Task FinishOperationAsync(bool requireRefreshBeforeCreate)
    {
        var admissionReleased = false;
        try
        {
            await DispatchAsync(() =>
            {
                if (requireRefreshBeforeCreate)
                {
                    _refreshRequiredBeforeCreate = true;
                    _requiresExplicitDraftUse = true;
                    if (IsActive)
                    {
                        this.RaisePropertyChanged(nameof(CanCreate));
                        this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
                    }
                }
                ReleaseAdmission();
                admissionReleased = true;
                SetBusy(false);
            }).ConfigureAwait(false);
        }
        catch (Exception) { }
        finally
        {
            if (!admissionReleased) ReleaseAdmission();
        }
    }

    private async Task MarkCreateOutcomeUnknownAsync(int generation)
    {
        try
        {
            await DispatchAsync(() =>
            {
                if (!IsCurrent(generation)) return;
                _refreshRequiredBeforeCreate = true;
                _requiresExplicitDraftUse = true;
                this.RaisePropertyChanged(nameof(CanCreate));
                this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
                SetState(ResearchExperimentsState.OutcomeUnknown);
            }).ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private bool TryAdmit(int generation, CancellationToken token)
    {
        if (!IsCurrent(generation) || token.IsCancellationRequested ||
            Interlocked.CompareExchange(ref _operationAdmitted, 1, 0) != 0) return false;
        if (IsCurrent(generation) && !token.IsCancellationRequested) return true;
        ReleaseAdmission();
        return false;
    }

    private void ReleaseAdmission() => Volatile.Write(ref _operationAdmitted, 0);

    private void UseCurrentDraft()
    {
        if (!CanUseCurrentDraft) return;
        _requiresExplicitDraftUse = false;
        this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
        this.RaisePropertyChanged(nameof(CanPrepareExport));
        this.RaisePropertyChanged(nameof(CanCopyExport));
        this.RaisePropertyChanged(nameof(CanCreate));
    }

    private void ResetDraft()
    {
        NewKind = null;
        NewQuestion = NewSetup = NewSoftwareVersion = NewDataVersion = NewReproductionSteps = NewSourceReferences =
            NewMeasureName = NewMeasureValue = NewMeasureUnit = string.Empty;
    }

    private IReadOnlyList<ResearchExperimentKindOption> BuildKindOptions() =>
    [new(ResearchExperimentKind.Example, Copy.Example), new(ResearchExperimentKind.Simulation, Copy.Simulation),
     new(ResearchExperimentKind.Measurement, Copy.Measurement)];

    private IReadOnlyList<ResearchExperimentKindFilterOption> BuildKindFilterOptions() =>
    [new(null, Copy.FilterAll), new(ResearchExperimentKind.Example, Copy.Example),
     new(ResearchExperimentKind.Simulation, Copy.Simulation), new(ResearchExperimentKind.Measurement, Copy.Measurement)];

    private void RebuildVisibleExperiments()
    {
        var selected = SelectedItem;
        _suppressListSelectionReset = true;
        try
        {
            VisibleExperiments.Clear();
            foreach (var row in Experiments)
                if (KindFilter is null || row.Experiment.Kind == KindFilter)
                    VisibleExperiments.Add(row);
        }
        finally { _suppressListSelectionReset = false; }
        if (selected is not null && VisibleExperiments.Contains(selected))
            this.RaisePropertyChanged(nameof(SelectedItem));
    }

    private void UpdateListState(bool completedRefresh = false)
    {
        if (_state is not (ResearchExperimentsState.Empty or ResearchExperimentsState.Ready or
            ResearchExperimentsState.FilterNoMatches or ResearchExperimentsState.Created) &&
            !(completedRefresh && _state == ResearchExperimentsState.Loading)) return;
        SetState(Experiments.Count == 0 ? ResearchExperimentsState.Empty :
            VisibleExperiments.Count == 0 ? ResearchExperimentsState.FilterNoMatches : ResearchExperimentsState.Ready);
    }

    private static string[] SplitLines(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n').Split('\n', StringSplitOptions.None);

    private Task DispatchAsync(Action action) => (_uiDispatcher ??
        throw new InvalidOperationException("The research-experiment view must attach its UI dispatcher before activation."))
        .InvokeAsync(action);

    private void Apply(ResearchExperimentListResult result)
    {
        if (!HasMatchingWorkspace || result.Status == ResearchExperimentOperationStatus.WorkspaceMismatch)
        {
            Experiments.Clear(); VisibleExperiments.Clear(); SelectedItem = null; SetState(ResearchExperimentsState.Unavailable); return;
        }
        Experiments.Clear();
        foreach (var experiment in result.Experiments) Experiments.Add(ToListItem(experiment));
        RebuildVisibleExperiments();
        _settingSelectionFromRefresh = true;
        try { SelectedItem = VisibleExperiments.FirstOrDefault(); _hasExplicitSelection = false; }
        finally { _settingSelectionFromRefresh = false; }
        UpdateListState(completedRefresh: true);
    }

    private ResearchExperimentListItem ToListItem(ResearchExperiment experiment) => new(experiment, KindLabel(experiment.Kind));

    private string KindLabel(ResearchExperimentKind kind) => kind switch
    {
        ResearchExperimentKind.Example => Copy.Example,
        ResearchExperimentKind.Simulation => Copy.Simulation,
        ResearchExperimentKind.Measurement => Copy.Measurement,
        _ => string.Empty
    };

    private bool IsCurrent(int generation) => IsActive && generation == Volatile.Read(ref _activation);
    private void SetState(ResearchExperimentsState state)
    {
        if (_state == state) return;
        _state = state;
        this.RaisePropertyChanged(nameof(Status));
    }
    private void SetBusy(bool value)
    {
        if (_isBusy == value) return;
        _isBusy = value;
        this.RaisePropertyChanged(nameof(IsBusy));
        this.RaisePropertyChanged(nameof(CanSaveQuestion));
        this.RaisePropertyChanged(nameof(CanSaveRawObservations));
        this.RaisePropertyChanged(nameof(CanSaveSetup));
        this.RaisePropertyChanged(nameof(CanSaveReproductionSteps));
        this.RaisePropertyChanged(nameof(CanSaveSourceReferences));
        this.RaisePropertyChanged(nameof(CanSaveVersions));
        this.RaisePropertyChanged(nameof(CanSaveMeasure));
        this.RaisePropertyChanged(nameof(CanRefresh));
        this.RaisePropertyChanged(nameof(CanAppendMeasure));
        this.RaisePropertyChanged(nameof(CanCreate));
        this.RaisePropertyChanged(nameof(CanUseCurrentDraft));
        this.RaisePropertyChanged(nameof(CanPrepareExport));
        this.RaisePropertyChanged(nameof(CanCopyExport));
    }
}

internal enum ResearchExperimentsState
{ Loading, Empty, FilterNoMatches, Ready, Created, InvalidInput, CreateFailure, OutcomeUnknown, OutcomeUnknownRefreshed, Unavailable, UnexpectedFailure }
