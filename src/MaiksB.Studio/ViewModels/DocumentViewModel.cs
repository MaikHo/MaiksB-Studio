using MaiksB.Studio.Localization;
using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using System.Runtime.ExceptionServices;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns document selection, inert preview state, and revision-checked search-hit opening.</summary>
public sealed class DocumentViewModel : ReactiveObject, IActivatableViewModel
{
    private enum DocumentStatusKind { Empty, ScanIncomplete, ScanUnreachable, ScanExcluded, ScanFailed, IndexPending, IndexUnexpected, IndexRefreshed }

    /// <summary>Safe document-opening failure categories.</summary>
    public enum DocumentOperationError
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
    private readonly Func<SearchHit, bool> _isSelectedHit;
    private readonly Action<SourceIndexedPresentation> _sourceIndexed;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private MarkdownDocument? _selectedDocument;
    private string? _selectedDocumentSourceId;
    private DocumentStatusKind _documentStatus;
    private DocumentOperationError? _operationError;

    internal DocumentViewModel(IObservable<SearchHit?> selectedHit, Func<SearchHit, bool> isSelectedHit, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, OpenSearchHit openSearchHit, IUiDispatcher uiDispatcher,
        Action<SourceIndexedPresentation> sourceIndexed)
    {
        ArgumentNullException.ThrowIfNull(selectedHit);
        _isSelectedHit = isSelectedHit ?? throw new ArgumentNullException(nameof(isSelectedHit));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _sourceIndexed = sourceIndexed ?? throw new ArgumentNullException(nameof(sourceIndexed));
        OpenResultCommand = ReactiveCommand.CreateFromTask<SearchHit>((hit, token) => _operations.RunAsync(
            (ct, session) => OpenSelectedHitCoreAsync(hit, ct, session), token,
            (error, session, ct) => SetOpenHitError(Classify(error), session, ct), ClearDocumentStatus),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(selectedHit.Select(hit => hit is not null), (idle, selected) => idle && selected));
        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language).Skip(1).Subscribe(_ => { this.RaisePropertyChanged(nameof(Copy)); this.RaisePropertyChanged(nameof(ScanSummary)); this.RaisePropertyChanged(nameof(OperationErrorMessage)); this.RaisePropertyChanged(nameof(DocumentStatus)); }).DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI activation owner for presentation subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>The shared lifecycle used to admit and reject document operations.</summary>
    internal WorkspaceOperationLifecycle Operations => _operations;
    /// <summary>Opens the selected revision-bound hit through Core.</summary>
    public ReactiveCommand<SearchHit, Unit> OpenResultCommand { get; }
    /// <summary>Localized labels from the shared window presentation context.</summary>
    public WorkspaceCopy Copy => _presentation.Copy;
    /// <summary>Latest bounded scan result presented as a document preview.</summary>
    public MarkdownScanResult? Scan { get => _scan; private set => SetScan(value, true); }
    /// <summary>Last complete scan retained across incomplete attempts.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;
    /// <summary>Currently selected neutral Markdown document.</summary>
    public MarkdownDocument? SelectedDocument { get => _selectedDocument; set => this.RaiseAndSetIfChanged(ref _selectedDocument, value); }
    /// <summary>Safe source-operation failure category.</summary>
    public DocumentOperationError? OperationError { get => _operationError; private set { if (_operationError == value) return; this.RaiseAndSetIfChanged(ref _operationError, value); this.RaisePropertyChanged(nameof(OperationErrorMessage)); } }
    /// <summary>Localized safe document-opening failure text.</summary>
    public string OperationErrorMessage => OperationError.HasValue ? Copy.ScanFailed : string.Empty;
    /// <summary>Localized document-opening or stale-hit status.</summary>
    public string DocumentStatus => OperationError.HasValue ? Copy.ScanFailed : FormatDocumentStatus(Copy, _documentStatus);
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

    internal void ApplyWorkspaceAdoption(WorkspaceOpenPresentation _)
    {
        var scanChanged = _scan is not null;
        var documentChanged = _selectedDocument is not null;
        var lastScanChanged = _lastCompleteScan is not null;
        var errorChanged = _operationError is not null;
        var statusChanged = _documentStatus != DocumentStatusKind.Empty;
        _scan = null;
        _selectedDocument = null;
        _selectedDocumentSourceId = null;
        _lastCompleteScan = null;
        _operationError = null;
        _documentStatus = DocumentStatusKind.Empty;

        List<Exception>? failures = null;
        void Publish(string property)
        {
            try { this.RaisePropertyChanged(property); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (scanChanged) Publish(nameof(Scan));
        Publish(nameof(ScanSummary));
        if (documentChanged) Publish(nameof(SelectedDocument));
        if (lastScanChanged) Publish(nameof(LastCompleteScan));
        if (errorChanged) { Publish(nameof(OperationError)); Publish(nameof(OperationErrorMessage)); }
        if (errorChanged || statusChanged) Publish(nameof(DocumentStatus));
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Document workspace reset observers failed.", failures);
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
        if (_selectedDocumentSourceId != sourceId) return;
        var scanChanged = _scan is not null;
        var documentChanged = _selectedDocument is not null;
        var lastScanChanged = _lastCompleteScan is not null;
        _scan = null;
        _selectedDocument = null;
        _selectedDocumentSourceId = null;
        _lastCompleteScan = null;
        List<Exception>? failures = null;
        void Publish(string property)
        {
            try { this.RaisePropertyChanged(property); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (scanChanged) Publish(nameof(Scan));
        Publish(nameof(ScanSummary));
        if (documentChanged) Publish(nameof(SelectedDocument));
        if (lastScanChanged) Publish(nameof(LastCompleteScan));
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Document revocation reset observers failed.", failures);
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
                        hit.SourceId, capture.SourceEpoch, requireVisible: true) || !_isSelectedHit(hit) ||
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
            var message = status switch
            {
                ScanStatus.Incomplete => DocumentStatusKind.ScanIncomplete, ScanStatus.Unreachable => DocumentStatusKind.ScanUnreachable,
                ScanStatus.Excluded => DocumentStatusKind.ScanExcluded, _ => DocumentStatusKind.ScanFailed
            };
            await SetDocumentStatusAsync(message, hit, capture, session, token);
        }
        else if (opened.Disposition is OpenSearchHitDisposition.ExpectedFailure or OpenSearchHitDisposition.UnexpectedFailure)
            await SetOpenHitErrorAsync(opened.Disposition == OpenSearchHitDisposition.ExpectedFailure ? DocumentOperationError.Expected : DocumentOperationError.Unexpected,
                hit, capture, session, token);
        return false;
    }

    private async Task<bool> ReconcileStaleHitAsync(SearchHit hit, SourceGrant grant, IWorkspaceSession store,
        IWorkspaceResources owner, int epoch, int sourceEpoch, WorkspaceOperationSession? session, CancellationToken token)
    {
        if (!_presentation.IsSourceProjectionCurrent(owner, store, hit.SourceId, sourceEpoch, true) || !_isSelectedHit(hit)) return false;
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
                SetDocumentStatus(DocumentStatusKind.IndexRefreshed);
            });
        }
        else if (GetReconciliationStatus(result) is { } status)
        {
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (CanApplyOpenHit(store, owner, hit, epoch, sourceEpoch, session, token)) SetDocumentStatus(status);
            });
        }
        return false;
    }

    private static DocumentStatusKind? GetReconciliationStatus(SourceReconciliationResult result) => result.Disposition switch
    {
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Incomplete => DocumentStatusKind.ScanIncomplete,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Unreachable => DocumentStatusKind.ScanUnreachable,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Excluded => DocumentStatusKind.ScanExcluded,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Failed => DocumentStatusKind.ScanFailed,
        SourceReconciliationDisposition.IndexUnavailable => DocumentStatusKind.IndexPending,
        SourceReconciliationDisposition.IndexFailed => DocumentStatusKind.IndexUnexpected,
        _ => null
    };

    private bool CanApplyOpenHit(IWorkspaceSession store, IWorkspaceResources owner, SearchHit hit, int epoch, int sourceEpoch,
        WorkspaceOperationSession? session, CancellationToken token) =>
        _operations.CanApply(session, token) && _presentation.IsCurrent(store, epoch) &&
        _presentation.IsSourceProjectionCurrent(owner, store, hit.SourceId, sourceEpoch, requireVisible: true) && _isSelectedHit(hit);

    private async Task SetDocumentStatusAsync(DocumentStatusKind status, SearchHit hit,
        (IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch, int SourceEpoch, SourceGrant[] Scope) capture,
        WorkspaceOperationSession? session, CancellationToken token) => await _uiDispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(session, token) || capture.Session is null || capture.Resources is null ||
                !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) ||
                !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, hit.SourceId, capture.SourceEpoch, true) || !_isSelectedHit(hit)) return;
            SetDocumentStatus(status);
        });

    private async Task SetOpenHitErrorAsync(DocumentOperationError error, SearchHit hit,
        (IWorkspaceSession? Session, IWorkspaceResources? Resources, int WorkspaceEpoch, int SourceEpoch, SourceGrant[] Scope) capture,
        WorkspaceOperationSession? session, CancellationToken token) => await _uiDispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(session, token) || capture.Session is null || capture.Resources is null ||
                !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) ||
                !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session, hit.SourceId, capture.SourceEpoch, true) || !_isSelectedHit(hit)) return;
            OperationError = error; this.RaisePropertyChanged(nameof(DocumentStatus));
        });

    private void SetOpenHitError(DocumentOperationError error, WorkspaceOperationSession session, CancellationToken token)
    {
        _uiDispatcher.Post(() =>
        {
            if (!_operations.CanApply(session, token)) return;
            OperationError = error; this.RaisePropertyChanged(nameof(DocumentStatus));
        });
    }

    private static DocumentOperationError Classify(Exception error) => error is ArgumentException or InvalidOperationException or IOException
        ? DocumentOperationError.Expected : DocumentOperationError.Unexpected;

    private void ClearDocumentStatus()
    {
        OperationError = null; SetDocumentStatus(DocumentStatusKind.Empty);
    }

    private void SetDocumentStatus(DocumentStatusKind value)
    {
        if (_documentStatus == value) return;
        _documentStatus = value; this.RaisePropertyChanged(nameof(DocumentStatus));
    }

    private static string FormatDocumentStatus(WorkspaceCopy copy, DocumentStatusKind status) => status switch
    {
        DocumentStatusKind.ScanIncomplete => copy.ScanIncomplete,
        DocumentStatusKind.ScanUnreachable => copy.ScanUnreachable,
        DocumentStatusKind.ScanExcluded => copy.ScanExcluded,
        DocumentStatusKind.ScanFailed => copy.ScanFailed,
        DocumentStatusKind.IndexPending => copy.IndexPending,
        DocumentStatusKind.IndexUnexpected => copy.IndexUnexpected,
        DocumentStatusKind.IndexRefreshed => copy.IndexRefreshed,
        _ => string.Empty
    };

    private void SetScan(MarkdownScanResult? value, bool selectFirstDocument)
    {
        this.RaiseAndSetIfChanged(ref _scan, value, nameof(Scan));
        this.RaisePropertyChanged(nameof(ScanSummary));
        if (selectFirstDocument && value?.Status == ScanStatus.Complete) SelectedDocument = value.Documents.FirstOrDefault();
    }
}
