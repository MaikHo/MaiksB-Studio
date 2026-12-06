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
    private enum BrowseStatusKind { Empty, Loading, Ready, NoDocuments, Incomplete, Unavailable, Failed, Cancelled, Revoked }

    /// <summary>Safe document-opening failure categories.</summary>
    public enum DocumentOperationError
    {
        /// <summary>A safe, expected failure when opening a document result.</summary>
        Expected,
        /// <summary>An unexpected failure with details withheld from the UI.</summary>
        Unexpected
    }

    private readonly OpenSearchHit _openSearchHit;
    private readonly BrowseSourceDocuments _browseSourceDocuments;
    private readonly IObservable<SourceGrant?> _selectedSource;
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
    private SourceGrant? _browseSource;
    private IReadOnlyList<MarkdownDocumentCandidate> _candidates = Array.Empty<MarkdownDocumentCandidate>();
    private MarkdownDocumentCandidate? _selectedCandidate;
    private BrowseStatusKind _browseStatus;
    private CancellationTokenSource? _sourceSelectionCancellation;
    private CancellationTokenSource? _openCancellation;
    private long _browseGeneration;
    private long _openGeneration;
    private bool _browsePending;
    private bool _hasExplicitlyOpenedDocument;

    internal DocumentViewModel(IObservable<SearchHit?> selectedHit, Func<SearchHit, bool> isSelectedHit,
        IObservable<SourceGrant?> selectedSource, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, OpenSearchHit openSearchHit, BrowseSourceDocuments browseSourceDocuments, IUiDispatcher uiDispatcher,
        Action<SourceIndexedPresentation> sourceIndexed)
    {
        ArgumentNullException.ThrowIfNull(selectedHit);
        _isSelectedHit = isSelectedHit ?? throw new ArgumentNullException(nameof(isSelectedHit));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));
        _browseSourceDocuments = browseSourceDocuments ?? throw new ArgumentNullException(nameof(browseSourceDocuments));
        _selectedSource = selectedSource ?? throw new ArgumentNullException(nameof(selectedSource));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _sourceIndexed = sourceIndexed ?? throw new ArgumentNullException(nameof(sourceIndexed));
        OpenResultCommand = ReactiveCommand.CreateFromTask<SearchHit>((hit, token) => _operations.RunAsync(
            (ct, session) => OpenSelectedHitCoreAsync(hit, ct, session), token,
            (error, session, ct) => SetOpenHitError(Classify(error), session, ct), ClearDocumentStatus),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(selectedHit.Select(hit => hit is not null), (idle, selected) => idle && selected));
        BrowseSourceCommand = ReactiveCommand.CreateFromTask(token => RunBrowseSourceAsync(token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.HasBrowseSource), (idle, selected) => idle && selected));
        OpenDocumentCommand = ReactiveCommand.CreateFromTask<MarkdownDocumentCandidate>((candidate, token) => RunOpenDocumentAsync(candidate, token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.SelectedCandidate).Select(candidate => candidate is not null), (idle, selected) => idle && selected));
        this.WhenActivated(disposables =>
        {
            _presentation.WhenAnyValue(owner => owner.Language).Subscribe(_ => { this.RaisePropertyChanged(nameof(Copy)); this.RaisePropertyChanged(nameof(ScanSummary)); this.RaisePropertyChanged(nameof(OperationErrorMessage)); this.RaisePropertyChanged(nameof(DocumentStatus)); this.RaisePropertyChanged(nameof(BrowseStatus)); this.RaisePropertyChanged(nameof(BrowseDocumentsLabel)); this.RaisePropertyChanged(nameof(OpenDocumentLabel)); }).DisposeWith(disposables);
            _selectedSource.Subscribe(OnSelectedSourceChanged).DisposeWith(disposables);
            _operations.WhenAnyValue(owner => owner.IsBusy).Where(busy => !busy).Subscribe(_ => TryStartPendingBrowse()).DisposeWith(disposables);
        });
    }

    private void OnSelectedSourceChanged(SourceGrant? source)
    {
        if (SameSource(_browseSource, source)) return;
        var previousSelectionCancellation = _sourceSelectionCancellation;
        var previousOpenCancellation = _openCancellation;
        var hadPreviousSource = _browseSource is not null;
        _browseGeneration++;
        _openGeneration++;
        _sourceSelectionCancellation = source is null ? null : new CancellationTokenSource();
        _openCancellation = null;
        _browseSource = source;
        _browsePending = source is not null;
        // Import/reindex may have selected this same source just before the selection
        // notification arrives. Keep its projection only when its recorded root still
        // matches the newly selected grant; a different source clears it immediately.
        var keepCurrentScan = !hadPreviousSource && IsScanForSource(_scan, source);
        var keepLastScan = !hadPreviousSource && IsScanForSource(_lastCompleteScan, source);
        var keepDocument = keepCurrentScan && _selectedDocumentSourceId == source?.SourceId;
        var scanChanged = _scan is not null && !keepCurrentScan;
        var lastScanChanged = _lastCompleteScan is not null && !keepLastScan;
        if (!keepCurrentScan) _scan = null;
        if (!keepLastScan) _lastCompleteScan = null;
        _candidates = Array.Empty<MarkdownDocumentCandidate>();
        _selectedCandidate = null;
        if (!keepDocument)
        {
            _selectedDocumentSourceId = null;
            _hasExplicitlyOpenedDocument = false;
            _selectedDocument = null;
        }
        _browseStatus = source is null ? BrowseStatusKind.Empty : BrowseStatusKind.Loading;
        List<Exception>? failures = null;
        try { CancelAndDispose(previousSelectionCancellation); }
        catch (Exception error) { (failures ??= []).Add(error); }
        try { CancelAndDispose(previousOpenCancellation); }
        catch (Exception error) { (failures ??= []).Add(error); }
        void Publish(string property)
        {
            try { this.RaisePropertyChanged(property); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        Publish(nameof(HasBrowseSource));
        if (scanChanged) Publish(nameof(Scan));
        Publish(nameof(ScanSummary));
        if (lastScanChanged) Publish(nameof(LastCompleteScan));
        Publish(nameof(DocumentCandidates));
        Publish(nameof(SelectedCandidate));
        Publish(nameof(SelectedDocument));
        Publish(nameof(BrowseStatus));
        TryStartPendingBrowse();
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Document source transition observers failed.", failures);
    }

    private async Task RunBrowseSourceAsync(CancellationToken commandToken)
    {
        var source = _browseSource;
        var lifetime = _sourceSelectionCancellation;
        var generation = _browseGeneration;
        if (source is null || lifetime is null) return;
        _browsePending = false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token);
        await _operations.RunAsync(async (token, operationSession) =>
        {
            var capture = await _uiDispatcher.InvokeAsync(() =>
            {
                var owner = _presentation.CaptureOwner();
                return (owner.Session, owner.Resources, owner.WorkspaceEpoch, SourceEpoch: _presentation.SourceEpoch(source.SourceId),
                    Scope: _presentation.CaptureOpenScope());
            });
            if (!CanApplyBrowse(source, generation, capture.Session, capture.Resources, capture.WorkspaceEpoch,
                    capture.SourceEpoch, operationSession, token)) return;
            var result = await _browseSourceDocuments.ListAsync(capture.Session!, capture.Session!.Id, source, capture.Scope, token).ConfigureAwait(false);
            if (result.Disposition == BrowseSourceDisposition.Cancelled)
            {
                await _uiDispatcher.InvokeAsync(() =>
                {
                    if (CanApplyCancelledBrowse(source, generation, capture.Session, capture.Resources, capture.WorkspaceEpoch,
                            capture.SourceEpoch, operationSession)) SetBrowseStatus(BrowseStatusKind.Cancelled);
                });
                return;
            }
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (!CanApplyBrowse(source, generation, capture.Session, capture.Resources, capture.WorkspaceEpoch,
                        capture.SourceEpoch, operationSession, token)) return;
                _candidates = result.Candidates.ToArray();
                _selectedCandidate = null;
                _browseStatus = result.Disposition switch
                {
                    BrowseSourceDisposition.Complete when _candidates.Count == 0 => BrowseStatusKind.NoDocuments,
                    BrowseSourceDisposition.Complete => BrowseStatusKind.Ready,
                    BrowseSourceDisposition.Incomplete => BrowseStatusKind.Incomplete,
                    BrowseSourceDisposition.Cancelled => BrowseStatusKind.Cancelled,
                    BrowseSourceDisposition.NotAuthorized => BrowseStatusKind.Revoked,
                    BrowseSourceDisposition.Unavailable => BrowseStatusKind.Unavailable,
                    _ => BrowseStatusKind.Failed
                };
                this.RaisePropertyChanged(nameof(DocumentCandidates));
                this.RaisePropertyChanged(nameof(SelectedCandidate));
                this.RaisePropertyChanged(nameof(BrowseStatus));
            });
        }, linked.Token, (error, session, token) =>
        {
            _uiDispatcher.Post(() =>
            {
                if (_operations.CanApply(session, token) && IsBrowseGenerationCurrent(source, generation))
                    SetBrowseStatus(BrowseStatusKind.Failed);
            });
        }, () => SetBrowseStatus(BrowseStatusKind.Loading)).ConfigureAwait(false);
    }

    private async Task RunOpenDocumentAsync(MarkdownDocumentCandidate candidate, CancellationToken commandToken)
    {
        var source = _browseSource;
        var lifetime = _sourceSelectionCancellation;
        var generation = _browseGeneration;
        var openGeneration = _openGeneration;
        if (source is null || lifetime is null || !DocumentCandidates.Contains(candidate)) return;
        var previousBrowseStatus = _browseStatus;
        var openCancellation = new CancellationTokenSource();
        _openCancellation = openCancellation;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, lifetime.Token, openCancellation.Token);
        try
        {
            await _operations.RunAsync(async (token, operationSession) =>
            {
                var capture = await _uiDispatcher.InvokeAsync(() =>
                {
                    var owner = _presentation.CaptureOwner();
                    return (owner.Session, owner.Resources, owner.WorkspaceEpoch, SourceEpoch: _presentation.SourceEpoch(source.SourceId),
                        Scope: _presentation.CaptureOpenScope());
                });
                if (!CanApplyBrowse(source, generation, capture.Session, capture.Resources, capture.WorkspaceEpoch,
                        capture.SourceEpoch, operationSession, token) || !IsOpenGenerationCurrent(openGeneration, candidate)) return;
                var result = await _browseSourceDocuments.OpenAsync(capture.Session!, capture.Session!.Id, source, capture.Scope,
                    candidate, token).ConfigureAwait(false);
                if (result.Disposition == BrowseSourceDisposition.Cancelled)
                {
                    await _uiDispatcher.InvokeAsync(() =>
                    {
                        if (CanApplyCancelledBrowse(source, generation, capture.Session, capture.Resources, capture.WorkspaceEpoch,
                                capture.SourceEpoch, operationSession) && IsOpenGenerationCurrent(openGeneration, candidate))
                            SetBrowseStatus(BrowseStatusKind.Cancelled);
                    });
                    return;
                }
                await _uiDispatcher.InvokeAsync(() =>
                {
                    if (!CanApplyBrowse(source, generation, capture.Session, capture.Resources, capture.WorkspaceEpoch,
                            capture.SourceEpoch, operationSession, token) || !IsOpenGenerationCurrent(openGeneration, candidate)) return;
                    if (result.Disposition == BrowseSourceDisposition.Complete && result.Document is { } document)
                    {
                        SetExplicitlyOpenedDocument(source.SourceId, document);
                        SetBrowseStatus(previousBrowseStatus == BrowseStatusKind.Incomplete
                            ? BrowseStatusKind.Incomplete : BrowseStatusKind.Ready);
                    }
                    else
                    {
                        _selectedDocumentSourceId = null;
                        _hasExplicitlyOpenedDocument = false;
                        SelectedDocument = null;
                        SetBrowseStatus(result.Disposition switch
                        {
                            BrowseSourceDisposition.Cancelled => BrowseStatusKind.Cancelled,
                            BrowseSourceDisposition.NotAuthorized => BrowseStatusKind.Revoked,
                            BrowseSourceDisposition.Unavailable => BrowseStatusKind.Unavailable,
                            _ => BrowseStatusKind.Failed
                        });
                    }
                });
            }, linked.Token, (error, session, token) =>
            {
                _uiDispatcher.Post(() =>
                {
                    if (_operations.CanApply(session, token) && IsBrowseGenerationCurrent(source, generation) &&
                        IsOpenGenerationCurrent(openGeneration, candidate)) SetBrowseStatus(BrowseStatusKind.Failed);
                });
            }, () => SetBrowseStatus(BrowseStatusKind.Loading)).ConfigureAwait(false);
        }
        finally
        {
            if (ReferenceEquals(_openCancellation, openCancellation)) _openCancellation = null;
            openCancellation.Dispose();
        }
    }

    private bool CanApplyBrowse(SourceGrant source, long generation, IWorkspaceSession? session, IWorkspaceResources? owner,
        int workspaceEpoch, int sourceEpoch, WorkspaceOperationSession operation, CancellationToken token) =>
        session is not null && owner is not null && ReferenceEquals(owner.Session, session) &&
        IsBrowseGenerationCurrent(source, generation) && _operations.CanApply(operation, token) &&
        _presentation.IsCurrent(session, workspaceEpoch) &&
        _presentation.IsSourceProjectionCurrent(owner, session, source.SourceId, sourceEpoch, requireVisible: true) &&
        _presentation.Sources.Any(item => item.IsEnabled && item.SourceId == source.SourceId && SourcePathRules.SamePath(item.Root, source.Root));

    private bool CanApplyCancelledBrowse(SourceGrant source, long generation, IWorkspaceSession? session, IWorkspaceResources? owner,
        int workspaceEpoch, int sourceEpoch, WorkspaceOperationSession operation) =>
        session is not null && owner is not null && ReferenceEquals(owner.Session, session) &&
        IsBrowseGenerationCurrent(source, generation) && _operations.CanApply(operation, CancellationToken.None) &&
        _presentation.IsCurrent(session, workspaceEpoch) &&
        _presentation.IsSourceProjectionCurrent(owner, session, source.SourceId, sourceEpoch, requireVisible: true);

    private bool IsBrowseGenerationCurrent(SourceGrant source, long generation) => generation == _browseGeneration &&
        SameSource(_browseSource, source);

    private bool IsOpenGenerationCurrent(long generation, MarkdownDocumentCandidate candidate) =>
        generation == _openGeneration && ReferenceEquals(_selectedCandidate, candidate) && DocumentCandidates.Contains(candidate);

    private static bool SameSource(SourceGrant? left, SourceGrant? right) => left is null ? right is null : right is not null &&
        left.IsEnabled == right.IsEnabled && left.SourceId == right.SourceId && SourcePathRules.SamePath(left.Root, right.Root);

    private static bool IsScanForSource(MarkdownScanResult? scan, SourceGrant? source)
    {
        if (scan?.SourcePath is null || source is not { IsEnabled: true } || string.IsNullOrWhiteSpace(source.Root)) return false;
        try { return SourcePathRules.SamePath(scan.SourcePath, source.Root); }
        catch (ArgumentException) { return false; }
    }

    private void TryStartPendingBrowse()
    {
        if (!_browsePending || _browseSource is null || !_operations.IsActive || _operations.IsBusy) return;
        _ = BrowseSourceCommand.Execute().Subscribe();
    }

    private void SetBrowseStatus(BrowseStatusKind value)
    {
        if (_browseStatus == value) return;
        _browseStatus = value;
        this.RaisePropertyChanged(nameof(BrowseStatus));
    }

    private static void CancelAndDispose(CancellationTokenSource? cancellation)
    {
        if (cancellation is null) return;
        try { cancellation.Cancel(); }
        finally { cancellation.Dispose(); }
    }

    /// <summary>ReactiveUI activation owner for presentation subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>The shared lifecycle used to admit and reject document operations.</summary>
    internal WorkspaceOperationLifecycle Operations => _operations;
    /// <summary>Opens the selected revision-bound hit through Core.</summary>
    public ReactiveCommand<SearchHit, Unit> OpenResultCommand { get; }
    /// <summary>Lists bounded documents for the currently selected authorized source.</summary>
    public ReactiveCommand<Unit, Unit> BrowseSourceCommand { get; }
    /// <summary>Opens only the currently selected candidate from the current bounded listing.</summary>
    public ReactiveCommand<MarkdownDocumentCandidate, Unit> OpenDocumentCommand { get; }
    /// <summary>Localized labels from the shared window presentation context.</summary>
    public WorkspaceCopy Copy => _presentation.Copy;
    /// <summary>Latest bounded scan result presented as a document preview.</summary>
    public MarkdownScanResult? Scan { get => _scan; private set => SetScan(value, true); }
    /// <summary>Last complete scan retained across incomplete attempts.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;
    /// <summary>Currently selected neutral Markdown document.</summary>
    public MarkdownDocument? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            _hasExplicitlyOpenedDocument = false;
            this.RaiseAndSetIfChanged(ref _selectedDocument, value);
        }
    }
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
    /// <summary>Metadata-only document candidates from the currently selected source.</summary>
    public IReadOnlyList<MarkdownDocumentCandidate> DocumentCandidates
    {
        get => _candidates;
        private set => this.RaiseAndSetIfChanged(ref _candidates, value);
    }
    /// <summary>The candidate selected for explicit opening.</summary>
    public MarkdownDocumentCandidate? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            if (ReferenceEquals(_selectedCandidate, value)) return;
            _selectedCandidate = value;
            this.RaisePropertyChanged();
            _openGeneration++;
            try { _openCancellation?.Cancel(); } catch (ObjectDisposedException) { }
            _openCancellation = null;
            if (_selectedDocumentSourceId == _browseSource?.SourceId)
            {
                _selectedDocumentSourceId = null;
                _hasExplicitlyOpenedDocument = false;
                SelectedDocument = null;
            }
        }
    }
    /// <summary>Localized state for the source's bounded document listing and explicit opening.</summary>
    public string BrowseStatus => _browseStatus switch
    {
        BrowseStatusKind.Loading => Copy.BrowseLoading,
        BrowseStatusKind.NoDocuments => Copy.BrowseEmpty,
        BrowseStatusKind.Incomplete => Copy.BrowseIncomplete,
        BrowseStatusKind.Unavailable or BrowseStatusKind.Revoked => Copy.BrowseUnavailable,
        BrowseStatusKind.Failed => Copy.BrowseFailed,
        BrowseStatusKind.Cancelled => Copy.BrowseCancelled,
        _ => string.Empty
    };
    /// <summary>Whether a currently selected source is available for browsing.</summary>
    public bool HasBrowseSource => _browseSource is not null;
    /// <summary>Localized action to list documents for the selected source.</summary>
    public string BrowseDocumentsLabel => Copy.BrowseDocuments;
    /// <summary>Localized action to open the selected document.</summary>
    public string OpenDocumentLabel => Copy.OpenDocument;

    internal void ApplyWorkspaceAdoption(WorkspaceOpenPresentation _)
    {
        OnSelectedSourceChanged(null);
        var scanChanged = _scan is not null;
        var documentChanged = _selectedDocument is not null;
        var lastScanChanged = _lastCompleteScan is not null;
        var errorChanged = _operationError is not null;
        var statusChanged = _documentStatus != DocumentStatusKind.Empty;
        _scan = null;
        _selectedDocument = null;
        _selectedDocumentSourceId = null;
        _hasExplicitlyOpenedDocument = false;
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
        SetScan(result.Scan, selectFirstDocument: !_hasExplicitlyOpenedDocument);
        if (result.Scan.Status == ScanStatus.Complete)
        {
            if (!_hasExplicitlyOpenedDocument) _selectedDocumentSourceId = result.SourceId;
            _lastCompleteScan = result.Scan;
            this.RaisePropertyChanged(nameof(LastCompleteScan));
        }
    }

    internal void OnSourceRevoked(string sourceId)
    {
        if (_browseSource?.SourceId == sourceId) OnSelectedSourceChanged(null);
        if (_selectedDocumentSourceId != sourceId) return;
        var scanChanged = _scan is not null;
        var documentChanged = _selectedDocument is not null;
        var lastScanChanged = _lastCompleteScan is not null;
        _scan = null;
        _selectedDocument = null;
        _selectedDocumentSourceId = null;
        _hasExplicitlyOpenedDocument = false;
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
                SetScan(scan, false); _lastCompleteScan = scan;
                this.RaisePropertyChanged(nameof(LastCompleteScan)); SetExplicitlyOpenedDocument(hit.SourceId, document); committed = true;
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

    private void SetExplicitlyOpenedDocument(string sourceId, MarkdownDocument document)
    {
        _selectedDocumentSourceId = sourceId;
        _hasExplicitlyOpenedDocument = true;
        this.RaiseAndSetIfChanged(ref _selectedDocument, document, nameof(SelectedDocument));
    }
}
