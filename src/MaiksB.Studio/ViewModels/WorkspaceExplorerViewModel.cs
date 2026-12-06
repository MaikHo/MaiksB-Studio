using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using System.Collections.ObjectModel;

namespace MaiksB.Studio.ViewModels;

/// <summary>Selectable interface language for the desktop shell.</summary>
public enum UiLanguage
{
    /// <summary>German interface text.</summary>
    Deutsch,

    /// <summary>English interface text.</summary>
    English
}
/// <summary>Localized labels displayed by the empty workspace shell.</summary>
/// <param name="AppTitle">The application title.</param>
/// <param name="WorkspaceLabel">The workspace section label.</param>
/// <param name="LanguageButton">The label for switching to the other language.</param>
/// <param name="EmptyTitle">The empty workspace heading.</param>
/// <param name="EmptyDescription">The explanation shown while no workspace is open.</param>
/// <param name="ImportFolder">The explicit source folder picker label.</param>
/// <param name="ScanComplete">Complete scan message with a document count placeholder.</param>
/// <param name="ScanIncomplete">Incomplete scan message.</param>
/// <param name="ScanUnreachable">Unavailable source message.</param>
/// <param name="ScanExcluded">Message shown for a selected but excluded source.</param>
/// <param name="ScanFailed">Failed scan message.</param>
/// <param name="ScanCancelled">Cancelled scan message.</param>
/// <param name="IndexPending">Message shown after grant commit when indexing needs a retry.</param>
/// <param name="IndexUnexpected">Message shown after grant commit when an unexpected index defect occurred.</param>
/// <param name="ImportIndexedNoPreview">Message shown when indexing committed but cancellation suppressed the new preview.</param>
/// <param name="CancelImport">The active folder-picker cancel action.</param>
/// <param name="OpenWorkspace">The explicit workspace folder action.</param>
/// <param name="Search">The local full-text search action.</param>
/// <param name="SearchPlaceholder">The bounded query hint.</param>
/// <param name="Reindex">The selected-source reconciliation action.</param>
/// <param name="Revoke">The selected-source revocation action.</param>
/// <param name="RetryCleanup">The action to retry derived-index cleanup for a revoked source.</param>
/// <param name="RevocationComplete">The safe message shown when revocation and cleanup complete.</param>
/// <param name="RevocationPending">The safe message shown when cleanup remains pending after revocation.</param>
/// <param name="RevocationUnknown">The safe message shown when the authoritative grant state is unknown.</param>
/// <param name="RevocationFailed">The safe message shown when revocation did not commit.</param>
/// <param name="RevocationUnexpected">The safe message shown for an unexpected revocation failure.</param>
/// <param name="RevocationUnexpectedComplete">The safe message shown when an unexpected failure occurred but cleanup completed.</param>
/// <param name="RevocationCancelled">The safe message shown when revocation is cancelled before commit.</param>
/// <param name="RevocationReauthorized">The safe message shown when cleanup is skipped after reauthorization.</param>
/// <param name="RevocationIndexUnknown">The safe message shown when pending index state could not be read during workspace opening.</param>
/// <param name="OpenResult">The revision-checked result action.</param>
/// <param name="Sources">The granted-source list heading.</param>
/// <param name="WorkspaceClosed">The no-workspace status.</param>
/// <param name="SearchResults">Localized result count.</param>
/// <param name="IndexRefreshed">Localized stale-revision result.</param>
/// <param name="MarkdownTab">The source document tab.</param>
/// <param name="SearchResultsTab">The search result tab.</param>
public sealed record WorkspaceCopy(
    string AppTitle,
    string WorkspaceLabel,
    string LanguageButton,
    string EmptyTitle,
    string EmptyDescription,
    string ImportFolder,
    string ScanComplete,
    string ScanIncomplete,
    string ScanUnreachable,
    string ScanExcluded,
    string ScanFailed,
    string ScanCancelled,
    string IndexPending,
    string IndexUnexpected,
    string ImportIndexedNoPreview,
    string CancelImport,
    string OpenWorkspace,
    string Search,
    string SearchPlaceholder,
    string Reindex,
    string Revoke,
    string RetryCleanup,
    string RevocationComplete,
    string RevocationPending,
    string RevocationUnknown,
    string RevocationFailed,
    string RevocationUnexpected,
    string RevocationUnexpectedComplete,
    string RevocationCancelled,
    string RevocationReauthorized,
    string RevocationIndexUnknown,
    string OpenResult,
    string Sources,
    string WorkspaceClosed,
    string SearchResults,
    string IndexRefreshed,
    string MarkdownTab,
    string SearchResultsTab)
{
    /// <summary>Returns the shell text from the localized resources for the requested language.</summary>
    /// <param name="language">The selected interface language.</param>
    /// <returns>Localized labels for the workspace shell.</returns>
    public static WorkspaceCopy For(UiLanguage language)
    {
        var culture = language switch
        {
            UiLanguage.Deutsch => WorkspaceResources.GermanCulture,
            UiLanguage.English => WorkspaceResources.EnglishCulture,
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
        };

        return new WorkspaceCopy(
            WorkspaceResources.GetString(nameof(AppTitle), culture),
            WorkspaceResources.GetString(nameof(WorkspaceLabel), culture),
            WorkspaceResources.GetString(nameof(LanguageButton), culture),
            WorkspaceResources.GetString(nameof(EmptyTitle), culture),
            WorkspaceResources.GetString(nameof(EmptyDescription), culture),
            WorkspaceResources.GetString(nameof(ImportFolder), culture),
            WorkspaceResources.GetString(nameof(ScanComplete), culture),
            WorkspaceResources.GetString(nameof(ScanIncomplete), culture),
            WorkspaceResources.GetString(nameof(ScanUnreachable), culture),
            WorkspaceResources.GetString(nameof(ScanExcluded), culture),
            WorkspaceResources.GetString(nameof(ScanFailed), culture),
            WorkspaceResources.GetString(nameof(ScanCancelled), culture),
            WorkspaceResources.GetString(nameof(IndexPending), culture),
            WorkspaceResources.GetString(nameof(IndexUnexpected), culture),
            WorkspaceResources.GetString(nameof(ImportIndexedNoPreview), culture),
            WorkspaceResources.GetString(nameof(CancelImport), culture),
            WorkspaceResources.GetString(nameof(OpenWorkspace), culture),
            WorkspaceResources.GetString(nameof(Search), culture),
            WorkspaceResources.GetString(nameof(SearchPlaceholder), culture),
            WorkspaceResources.GetString(nameof(Reindex), culture),
            WorkspaceResources.GetString(nameof(Revoke), culture),
            WorkspaceResources.GetString(nameof(RetryCleanup), culture),
            WorkspaceResources.GetString(nameof(RevocationComplete), culture),
            WorkspaceResources.GetString(nameof(RevocationPending), culture),
            WorkspaceResources.GetString(nameof(RevocationUnknown), culture),
            WorkspaceResources.GetString(nameof(RevocationFailed), culture),
            WorkspaceResources.GetString(nameof(RevocationUnexpected), culture),
            WorkspaceResources.GetString(nameof(RevocationUnexpectedComplete), culture),
            WorkspaceResources.GetString(nameof(RevocationCancelled), culture),
            WorkspaceResources.GetString(nameof(RevocationReauthorized), culture),
            WorkspaceResources.GetString(nameof(RevocationIndexUnknown), culture),
            WorkspaceResources.GetString(nameof(OpenResult), culture),
            WorkspaceResources.GetString(nameof(Sources), culture),
            WorkspaceResources.GetString(nameof(WorkspaceClosed), culture),
            WorkspaceResources.GetString(nameof(SearchResults), culture),
            WorkspaceResources.GetString(nameof(IndexRefreshed), culture),
            WorkspaceResources.GetString(nameof(MarkdownTab), culture),
            WorkspaceResources.GetString(nameof(SearchResultsTab), culture));
    }
}

/// <summary>Transitional document state for import previews and revision-checked result opening.</summary>
public sealed class WorkspaceExplorerViewModel : ReactiveObject, IActivatableViewModel
{
    /// <summary>Safe document-opening failure categories.</summary>
    public enum ExplorerOperationError
    {
        /// <summary>A safe, expected failure when opening a document result.</summary>
        Expected,
        /// <summary>An unexpected failure with details withheld from the UI.</summary>
        Unexpected
    }

    private readonly OpenSearchHit _openSearchHit;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly SearchViewModel _search;
    private readonly Action<SourceIndexedPresentation> _sourceIndexed;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private UiLanguage _language = UiLanguage.Deutsch;
    private WorkspaceCopy _copy = WorkspaceCopy.For(UiLanguage.Deutsch);
    private MarkdownDocument? _selectedDocument;
    private string? _selectedDocumentSourceId;
    private string _documentStatus = string.Empty;
    private ExplorerOperationError? _operationError;

    internal WorkspaceExplorerViewModel(SearchViewModel search, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, OpenSearchHit openSearchHit, IUiDispatcher uiDispatcher,
        Action<SourceIndexedPresentation> sourceIndexed)
    {
        _search = search ?? throw new ArgumentNullException(nameof(search));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _sourceIndexed = sourceIndexed ?? throw new ArgumentNullException(nameof(sourceIndexed));
        OpenResultCommand = ReactiveCommand.CreateFromTask<SearchHit>((hit, token) => _operations.RunAsync(
            (ct, session) => OpenSelectedHitCoreAsync(hit, ct, session), token,
            (error, session, ct) => SetOpenHitError(Classify(error), session, ct), ClearDocumentStatus),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(_search.WhenAnyValue(owner => owner.SelectedHit).Select(hit => hit is not null), (idle, selected) => idle && selected));
        ToggleLanguage = ReactiveCommand.Create(() => { Language = Language == UiLanguage.Deutsch ? UiLanguage.English : UiLanguage.Deutsch; });
        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(owner => owner.Language).Select(WorkspaceCopy.For).Subscribe(copy => Copy = copy).DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI activation owner for presentation subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>The shared window operation lifecycle.</summary>
    public WorkspaceOperationLifecycle Operations => _operations;
    /// <summary>The independent search module composed with this document presentation.</summary>
    public SearchViewModel Search => _search;
    /// <summary>Switches the shared shell language between German and English.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLanguage { get; }
    /// <summary>Opens the selected revision-bound hit through Core.</summary>
    public ReactiveCommand<SearchHit, Unit> OpenResultCommand { get; }
    /// <summary>Selected language shared by the window presentation.</summary>
    public UiLanguage Language
    {
        get => _language;
        set { if (_language == value) return; this.RaiseAndSetIfChanged(ref _language, value); _presentation.Language = value; }
    }
    /// <summary>Localized workspace and document labels shared by the shell.</summary>
    public WorkspaceCopy Copy { get => _copy; private set { this.RaiseAndSetIfChanged(ref _copy, value); this.RaisePropertyChanged(nameof(ScanSummary)); this.RaisePropertyChanged(nameof(OperationErrorMessage)); } }
    /// <summary>Latest bounded scan result presented as a document preview.</summary>
    public MarkdownScanResult? Scan { get => _scan; private set => SetScan(value, true); }
    /// <summary>Last complete scan retained across incomplete attempts.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;
    /// <summary>Currently selected neutral Markdown document.</summary>
    public MarkdownDocument? SelectedDocument { get => _selectedDocument; set => this.RaiseAndSetIfChanged(ref _selectedDocument, value); }
    /// <summary>Safe source-operation failure category.</summary>
    public ExplorerOperationError? OperationError { get => _operationError; private set { if (_operationError == value) return; this.RaiseAndSetIfChanged(ref _operationError, value); this.RaisePropertyChanged(nameof(OperationErrorMessage)); } }
    /// <summary>Localized safe document-opening failure text.</summary>
    public string OperationErrorMessage => OperationError.HasValue ? Copy.ScanFailed : string.Empty;
    /// <summary>Localized document-opening or stale-hit status.</summary>
    public string DocumentStatus => OperationError.HasValue ? Copy.ScanFailed : _documentStatus;
    /// <summary>Localized scan summary without source paths.</summary>
    public string ScanSummary => Scan is null ? string.Empty : Scan.Status switch
    {
        ScanStatus.Complete => string.Format(Copy.ScanComplete, Scan.Documents.Count),
        ScanStatus.Incomplete => Copy.ScanIncomplete,
        ScanStatus.Unreachable => Copy.ScanUnreachable,
        ScanStatus.Excluded => Copy.ScanExcluded,
        ScanStatus.Cancelled => Copy.ScanCancelled,
        _ => Copy.ScanFailed
    };

    /// <summary>Starts the single window operation lifecycle for window activation.</summary>
    public void ActivateOperations()
    {
        if (!_uiDispatcher.CheckAccess()) throw new InvalidOperationException("Operation lifecycle changes must be serialized on the UI thread.");
        DeactivateOperations();
        _operations.Activate();
        _presentation.CaptureOwner().Resources?.Activate();
    }

    /// <summary>Cancels the active window generation so late presentation results are discarded.</summary>
    public void DeactivateOperations()
    {
        if (!_uiDispatcher.CheckAccess()) throw new InvalidOperationException("Operation lifecycle changes must be serialized on the UI thread.");
        _operations.Deactivate();
    }

    internal void ApplyWorkspaceAdoption(WorkspaceOpenPresentation _)
    {
        Scan = null;
        SelectedDocument = null;
        _selectedDocumentSourceId = null;
        _lastCompleteScan = null;
        this.RaisePropertyChanged(nameof(LastCompleteScan));
        _search.ClearForWorkspaceChange();
        ClearDocumentStatus();
    }

    internal void ApplySourceScan(SourceScanPresentation result)
    {
        if (!_uiDispatcher.CheckAccess()) throw new InvalidOperationException("Scan presentation must be committed on the UI thread.");
        if (!(result.AllowCancelledToken
                ? result.OperationSession is null || _operations.CanApply(result.OperationSession, result.OperationSession.Token)
                : _operations.CanApply(result.OperationSession, result.OperationToken)) ||
            !_presentation.IsCurrent(result.Store, result.WorkspaceEpoch)) return;
        if (result.SourceId is not null && result.SourceEpoch.HasValue &&
            !_presentation.IsCurrentSourceProjection(result.SourceId, result.SourceEpoch.Value, requireVisible: false)) return;
        Scan = result.Scan;
        if (result.Scan.Status == ScanStatus.Complete)
        {
            _selectedDocumentSourceId = result.SourceId;
            _lastCompleteScan = result.Scan;
            this.RaisePropertyChanged(nameof(LastCompleteScan));
        }
    }

    internal void OnSourceRevoked(string sourceId)
    {
        _search.RemoveSource(sourceId);
        if (_selectedDocumentSourceId != sourceId) return;
        Scan = null;
        SelectedDocument = null;
        _selectedDocumentSourceId = null;
        _lastCompleteScan = null;
        this.RaisePropertyChanged(nameof(LastCompleteScan));
    }

    /// <summary>Opens a selected search hit only after current workspace, source, grant, and revision checks.</summary>
    public Task<bool> OpenSelectedHitAsync(SearchHit hit, CancellationToken cancellationToken = default) =>
        OpenSelectedHitCoreAsync(hit, cancellationToken, null);

    private async Task<bool> OpenSelectedHitCoreAsync(SearchHit hit, CancellationToken token, WorkspaceOperationSession? session)
    {
        var capture = await _uiDispatcher.InvokeAsync(() =>
        {
            var owner = _presentation.CaptureOwner();
            return (owner.Session, owner.Resources, owner.WorkspaceEpoch, SourceEpoch: _presentation.SourceEpoch(hit.SourceId),
                Scope: _presentation.CaptureOpenScope());
        });
        if (capture.Session is null || capture.Resources is null || !ReferenceEquals(capture.Resources.Session, capture.Session) ||
            !_operations.CanApply(session, token)) return false;
        var opened = await _openSearchHit.ExecuteAsync(capture.Session, capture.Session.Id, hit, capture.Scope, token).ConfigureAwait(false);
        if (token.IsCancellationRequested || !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) || !_operations.CanApply(session, token)) return false;
        if (opened.Disposition == OpenSearchHitDisposition.Opened && opened.Grant is { } grant && opened.Scan is { } scan && opened.Document is { } document)
        {
            var committed = false;
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (!_operations.CanApply(session, token) || !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session,
                        hit.SourceId, capture.SourceEpoch, requireVisible: true) || !_search.IsSelected(hit) ||
                    !_presentation.Sources.Any(source => source.SourceId == hit.SourceId && SourcePathRules.SamePath(source.Root, grant.Root))) return;
                SetScan(scan, false); _selectedDocumentSourceId = hit.SourceId; _lastCompleteScan = scan;
                this.RaisePropertyChanged(nameof(LastCompleteScan)); SelectedDocument = document; committed = true;
            });
            return committed;
        }
        if (opened.Disposition == OpenSearchHitDisposition.Stale && opened.Grant is { } stale &&
            await ReconcileStaleHitAsync(hit, stale, capture.Session, capture.Resources, capture.WorkspaceEpoch, capture.SourceEpoch, session, token))
            return false;
        if (opened.Disposition == OpenSearchHitDisposition.Unavailable && opened.ScanStatus is { } status && status != ScanStatus.Cancelled)
        {
            Func<WorkspaceCopy, string> message = status switch
            {
                ScanStatus.Incomplete => copy => copy.ScanIncomplete, ScanStatus.Unreachable => copy => copy.ScanUnreachable,
                ScanStatus.Excluded => copy => copy.ScanExcluded, _ => copy => copy.ScanFailed
            };
            await SetDocumentStatusAsync(message, hit, capture, session, token);
        }
        else if (opened.Disposition is OpenSearchHitDisposition.ExpectedFailure or OpenSearchHitDisposition.UnexpectedFailure)
            await SetOpenHitErrorAsync(opened.Disposition == OpenSearchHitDisposition.ExpectedFailure ? ExplorerOperationError.Expected : ExplorerOperationError.Unexpected,
                hit, capture, session, token);
        return false;
    }

    private async Task<bool> ReconcileStaleHitAsync(SearchHit hit, SourceGrant grant, IWorkspaceSession store,
        IWorkspaceResources owner, int epoch, int sourceEpoch, WorkspaceOperationSession? session, CancellationToken token)
    {
        if (!_presentation.IsSourceProjectionCurrent(owner, store, hit.SourceId, sourceEpoch, true) || !_search.IsSelected(hit)) return false;
        var reconciler = _presentation.ReconcilerForCurrentOwner(owner, grant);
        if (reconciler is null) return false;
        var result = await reconciler.ReconcileAsync(grant, token).ConfigureAwait(false);
        if (token.IsCancellationRequested || !_presentation.IsCurrent(store, epoch) || !_operations.CanApply(session, token)) return false;
        if (result.Disposition == SourceReconciliationDisposition.Indexed && result.Scan is { } scan)
        {
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (!CanApplyOpenHit(store, owner, hit, epoch, sourceEpoch, session, token)) return;
                ApplySourceScan(new SourceScanPresentation(scan, hit.SourceId, store, epoch, sourceEpoch, session, token));
                _sourceIndexed(new SourceIndexedPresentation(hit.SourceId, store, owner, epoch, sourceEpoch));
                SetDocumentStatus(Copy.IndexRefreshed);
            });
        }
        else if (GetReconciliationStatus(result) is { } status)
        {
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (CanApplyOpenHit(store, owner, hit, epoch, sourceEpoch, session, token)) SetDocumentStatus(status(Copy));
            });
        }
        return false;
    }

    private static Func<WorkspaceCopy, string>? GetReconciliationStatus(SourceReconciliationResult result) => result.Disposition switch
    {
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Incomplete => copy => copy.ScanIncomplete,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Unreachable => copy => copy.ScanUnreachable,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Excluded => copy => copy.ScanExcluded,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Failed => copy => copy.ScanFailed,
        SourceReconciliationDisposition.IndexUnavailable => copy => copy.IndexPending,
        SourceReconciliationDisposition.IndexFailed => copy => copy.IndexUnexpected,
        _ => null
    };

    private bool CanApplyOpenHit(IWorkspaceSession store, IWorkspaceResources owner, SearchHit hit, int epoch, int sourceEpoch,
        WorkspaceOperationSession? session, CancellationToken token) =>
        _operations.CanApply(session, token) && _presentation.IsCurrent(store, epoch) &&
        _presentation.IsSourceProjectionCurrent(owner, store, hit.SourceId, sourceEpoch, requireVisible: true) && _search.IsSelected(hit);

    private async Task SetDocumentStatusAsync(Func<WorkspaceCopy, string> status, SearchHit hit,
        (IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch, int SourceEpoch, SourceGrant[] Scope) capture,
        WorkspaceOperationSession? session, CancellationToken token) => await _uiDispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(session, token) || capture.Session is null || capture.Resources is null ||
                !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) ||
                !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, hit.SourceId, capture.SourceEpoch, true) || !_search.IsSelected(hit)) return;
            SetDocumentStatus(status(Copy));
        });

    private async Task SetOpenHitErrorAsync(ExplorerOperationError error, SearchHit hit,
        (IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch, int SourceEpoch, SourceGrant[] Scope) capture,
        WorkspaceOperationSession? session, CancellationToken token) => await _uiDispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(session, token) || capture.Session is null || capture.Resources is null ||
                !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) ||
                !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, hit.SourceId, capture.SourceEpoch, true) || !_search.IsSelected(hit)) return;
            OperationError = error; this.RaisePropertyChanged(nameof(DocumentStatus));
        });

    private void SetOpenHitError(ExplorerOperationError error, WorkspaceOperationSession session, CancellationToken token)
    {
        _uiDispatcher.Post(() =>
        {
            if (!_operations.CanApply(session, token)) return;
            OperationError = error; this.RaisePropertyChanged(nameof(DocumentStatus));
        });
    }

    private static ExplorerOperationError Classify(Exception error) => error is ArgumentException or InvalidOperationException or IOException
        ? ExplorerOperationError.Expected : ExplorerOperationError.Unexpected;

    private void ClearDocumentStatus()
    {
        OperationError = null; SetDocumentStatus(string.Empty);
    }

    private void SetDocumentStatus(string value)
    {
        if (_documentStatus == value) return;
        _documentStatus = value; this.RaisePropertyChanged(nameof(DocumentStatus));
    }

    private void SetScan(MarkdownScanResult? value, bool selectFirstDocument)
    {
        this.RaiseAndSetIfChanged(ref _scan, value, nameof(Scan));
        this.RaisePropertyChanged(nameof(ScanSummary));
        if (selectFirstDocument && value?.Status == ScanStatus.Complete) SelectedDocument = value.Documents.FirstOrDefault();
    }
}
