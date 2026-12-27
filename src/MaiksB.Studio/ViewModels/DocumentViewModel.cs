using MaiksB.Studio.Localization;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using System.Runtime.ExceptionServices;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns document selection, inert preview state, and revision-checked search-hit opening.</summary>
public sealed partial class DocumentViewModel : ReactiveObject, IActivatableViewModel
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
    private readonly IObservable<SourceGrant?> _selectedSource;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Func<SearchHit, bool> _isSelectedHit;
    private readonly Func<SourceGrant[]> _captureOpenScope;
    private readonly Action<SourceIndexedPresentation> _sourceIndexed;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private MarkdownDocument? _selectedDocument;
    private IReadOnlyList<MarkdownBacklink> _backlinks = Array.Empty<MarkdownBacklink>();
    private MarkdownExplicitLinkGraph? _explicitGraph;
    private SourceRevisionObservation? _freshness;
    private OpenedSourceDocumentIdentity? _currentOpenedIdentity;
    private string? _selectedDocumentSourceId;
    private DocumentStatusKind _documentStatus;
    private DocumentOperationError? _operationError;
    private SourceGrant? _selectedSourceGrant;
    private bool _hasExplicitlyOpenedDocument;
    private bool _suppressBacklinkPublicationDuringRevocation;
    private long _openHitRequestGeneration;
    private string? _openHitRequestSourceId;
    private SourceBrowserViewModel? _browser;
    private BookmarkViewModel? _bookmarks;

    internal DocumentViewModel(IObservable<SearchHit?> selectedHit, Func<SearchHit, bool> isSelectedHit,
        Func<SourceGrant[]> captureOpenScope,
        IObservable<SourceGrant?> selectedSource, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations, OpenSearchHit openSearchHit, IUiDispatcher uiDispatcher,
        Action<SourceIndexedPresentation> sourceIndexed, OpenMarkdownEditSnapshot? editOpen = null)
    {
        ArgumentNullException.ThrowIfNull(selectedHit);
        _isSelectedHit = isSelectedHit ?? throw new ArgumentNullException(nameof(isSelectedHit));
        _captureOpenScope = captureOpenScope ?? throw new ArgumentNullException(nameof(captureOpenScope));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));
        _selectedSource = selectedSource ?? throw new ArgumentNullException(nameof(selectedSource));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _sourceIndexed = sourceIndexed ?? throw new ArgumentNullException(nameof(sourceIndexed));
        _editOpen = editOpen;
        OpenResultCommand = ReactiveCommand.CreateFromTask<SearchHit>((hit, token) => _operations.RunAsync(
            (ct, session) => OpenSelectedHitCoreAsync(hit, ct, session), token,
            (error, session, ct) => SetOpenHitError(Classify(error), session, ct), ClearDocumentStatus),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(selectedHit.Select(hit => hit is not null), (idle, selected) => idle && selected));
        OpenBacklinkCommand = ReactiveCommand.CreateFromTask<MarkdownBacklink>(
            (backlink, token) => OpenBacklinkAsync(backlink, token),
            _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy)
                .CombineLatest(this.WhenAnyValue(owner => owner.HasBacklinks), (idle, available) => idle && available));
        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(owner => owner.SelectedDocument).Subscribe(_ => this.RaisePropertyChanged(nameof(CanOpenEditorDraft))).DisposeWith(disposables);
            _presentation.WhenAnyValue(owner => owner.Sources).Subscribe(_ => RefreshEditorAuthority()).DisposeWith(disposables);
            _presentation.WhenAnyValue(owner => owner.Language).Subscribe(language => { if (_editorDraft is { } draft) draft.Language = language; this.RaisePropertyChanged(nameof(OpenEditorLabel)); }).DisposeWith(disposables);
            _operations.WhenAnyValue(owner => owner.IsBusy).Subscribe(_ => this.RaisePropertyChanged(nameof(CanOpenEditorDraft))).DisposeWith(disposables);
            Disposable.Create(InvalidateEditorDraft).DisposeWith(disposables);
            Disposable.Create(StopDocumentProjectionObservation).DisposeWith(disposables);
            _presentation.WhenAnyValue(owner => owner.Language).Subscribe(_ => { this.RaisePropertyChanged(nameof(Copy)); this.RaisePropertyChanged(nameof(BacklinksHeading)); this.RaisePropertyChanged(nameof(BacklinkOpenLabel)); this.RaisePropertyChanged(nameof(LinkProjectionNotice)); this.RaisePropertyChanged(nameof(GraphCopy)); this.RaisePropertyChanged(nameof(GraphSummary)); this.RaisePropertyChanged(nameof(GapCandidateEvidence)); this.RaisePropertyChanged(nameof(FreshnessEvidence)); this.RaisePropertyChanged(nameof(ScanSummary)); this.RaisePropertyChanged(nameof(OperationErrorMessage)); this.RaisePropertyChanged(nameof(DocumentStatus)); }).DisposeWith(disposables);
            _selectedSource.Subscribe(OnSelectedSourceChanged).DisposeWith(disposables);
        });
    }

    private void OnSelectedSourceChanged(SourceGrant? source)
    {
        if (SameSource(_selectedSourceGrant, source)) return;
        var hadPreviousSource = _selectedSourceGrant is not null;
        _selectedSourceGrant = source;
        // Import/reindex may have selected this same source just before the selection
        // notification arrives. Keep its projection only when its recorded root still
        // matches the newly selected grant; a different source clears it immediately.
        var keepCurrentScan = !hadPreviousSource && IsScanForSource(_scan, source);
        var keepLastScan = !hadPreviousSource && IsScanForSource(_lastCompleteScan, source);
        var keepDocument = keepCurrentScan && _selectedDocumentSourceId == source?.SourceId;
        var scanChanged = _scan is not null && !keepCurrentScan;
        var lastScanChanged = _lastCompleteScan is not null && !keepLastScan;
        var backlinksChanged = (_backlinks.Count > 0 || _explicitGraph is not null || _freshness is not null) && !keepDocument;
        if (!keepCurrentScan) _scan = null;
        if (!keepLastScan) _lastCompleteScan = null;
        if (!keepDocument)
        {
            InvalidateOpenHitProjection();
            _selectedDocumentSourceId = null;
            _hasExplicitlyOpenedDocument = false;
            _selectedDocument = null;
            _bookmarks?.SetCurrentDocument(null);
        }
        List<Exception>? failures = null;
        void Publish(string property)
        {
            try { this.RaisePropertyChanged(property); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (scanChanged) Publish(nameof(Scan));
        Publish(nameof(ScanSummary));
        if (lastScanChanged) Publish(nameof(LastCompleteScan));
        Publish(nameof(SelectedDocument));
        if (backlinksChanged) { Publish(nameof(Backlinks)); Publish(nameof(HasBacklinks)); Publish(nameof(ExplicitGraph)); Publish(nameof(HasExplicitGraph)); Publish(nameof(GraphSummary)); Publish(nameof(GapCandidateEvidence)); Publish(nameof(GapCandidatesLimited)); Publish(nameof(HasFreshnessEvidence)); Publish(nameof(FreshnessEvidence)); }
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Document source transition observers failed.", failures);
    }

    private static bool SameSource(SourceGrant? left, SourceGrant? right) => left is null ? right is null : right is not null &&
        left.SameVersion(right) && left.IsEnabled == right.IsEnabled && left.SourceId == right.SourceId && SourcePathRules.SamePath(left.Root, right.Root);

    private static bool IsScanForSource(MarkdownScanResult? scan, SourceGrant? source)
    {
        if (scan?.SourcePath is null || source is not { IsEnabled: true } || string.IsNullOrWhiteSpace(source.Root)) return false;
        try { return SourcePathRules.SamePath(scan.SourcePath, source.Root); }
        catch (ArgumentException) { return false; }
    }

    /// <summary>ReactiveUI activation owner for presentation subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>The shared lifecycle used to admit and reject document operations.</summary>
    internal WorkspaceOperationLifecycle Operations => _operations;
    /// <summary>Opens the selected revision-bound hit through Core.</summary>
    public ReactiveCommand<SearchHit, Unit> OpenResultCommand { get; }
    /// <summary>Opens one displayed incoming link through the bounded source-browser path.</summary>
    public ReactiveCommand<MarkdownBacklink, Unit> OpenBacklinkCommand { get; }
    /// <summary>The separately owned bounded source-browser presentation component.</summary>
    public SourceBrowserViewModel? Browser => _browser;
    /// <summary>The separately owned workspace bookmark presentation.</summary>
    public BookmarkViewModel? Bookmarks => _bookmarks;

    internal void AttachBookmarks(BookmarkViewModel bookmarks)
    {
        if (_bookmarks is not null) throw new InvalidOperationException("A bookmark module is already attached.");
        _bookmarks = bookmarks ?? throw new ArgumentNullException(nameof(bookmarks));
        this.RaisePropertyChanged(nameof(Bookmarks));
    }

    /// <summary>Attaches the single source-browser component composed for this document module.</summary>
    internal void AttachBrowser(SourceBrowserViewModel browser)
    {
        if (_browser is not null) throw new InvalidOperationException("A source browser is already attached.");
        _browser = browser ?? throw new ArgumentNullException(nameof(browser));
        _browser.AttachCurrentDocumentIdentityProvider(() => _currentOpenedIdentity);
        this.RaisePropertyChanged(nameof(Browser));
    }

    /// <summary>Localized labels from the shared window presentation context.</summary>
    public WorkspaceCopy Copy => _presentation.Copy;
    /// <summary>Latest bounded scan result presented as a document preview.</summary>
    public MarkdownScanResult? Scan { get => _scan; private set => SetScan(value, true); }
    /// <summary>Documents from a complete, already-scanned preview when no workspace or grant is active.</summary>
    public IReadOnlyList<MarkdownDocument> ScannedPreviewDocuments => CanChooseScannedDocument
        ? _scan!.Documents : Array.Empty<MarkdownDocument>();
    /// <summary>Whether the no-workspace import snapshot can be selected for read-only preview.</summary>
    public bool CanChooseScannedDocument => _presentation.CaptureOwner().Session is null &&
        _selectedSourceGrant is null && _scan is { Status: ScanStatus.Complete, SourcePath: not null, Documents.Count: > 0 };
    /// <summary>Last complete scan retained across incomplete attempts.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;
    /// <summary>Currently selected neutral Markdown document.</summary>
    public MarkdownDocument? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            var hadBacklinks = _backlinks.Count > 0 || _explicitGraph is not null || _freshness is not null;
            InvalidateOpenHitProjection();
            _browser?.InvalidateDocumentNavigation();
            _hasExplicitlyOpenedDocument = false;
            _selectedDocumentSourceId = null;
            _bookmarks?.SetCurrentDocument(null);
            this.RaiseAndSetIfChanged(ref _selectedDocument, value);
            if (hadBacklinks)
            {
                NotifyExplicitGraph();
                this.RaisePropertyChanged(nameof(Backlinks));
                this.RaisePropertyChanged(nameof(HasBacklinks));
            }
        }
    }
    /// <summary>Explicit incoming links from the same complete, grant-checked scan as the opened search hit.</summary>
    public IReadOnlyList<MarkdownBacklink> Backlinks => _backlinks;
    /// <summary>Whether the opened document has any explicit incoming links.</summary>
    public bool HasBacklinks => _backlinks.Count > 0;
    /// <summary>Bounded explicit-link projection from the exact opened search snapshot, never an authorization.</summary>
    public MarkdownExplicitLinkGraph? ExplicitGraph => _explicitGraph;
    /// <summary>Whether an explicitly opened search snapshot has a graph projection.</summary>
    public bool HasExplicitGraph => _explicitGraph is not null;
    /// <summary>Localized labels for the graph's read-only edge and node evidence.</summary>
    public ExplicitGraphCopy GraphCopy => ExplicitGraphCopy.For(_presentation.Language);
    /// <summary>Counts and completeness of the captured projection, not a live graph.</summary>
    public string GraphSummary => _explicitGraph is { } graph
        ? string.Format(graph.IsComplete ? GraphCopy.Complete : GraphCopy.Limited, graph.Nodes.Count, graph.Edges.Count)
        : string.Empty;

    /// <summary>Separate localized evidence of unresolved explicit targets in the captured graph scan.</summary>
    public IReadOnlyList<string> GapCandidateEvidence => _explicitGraph?.GapCandidates.Select(candidate =>
        string.Format(candidate.MatchCount == 0 ? GraphCopy.GapMissing : GraphCopy.GapAmbiguous,
            candidate.OriginPath, candidate.TargetPath, candidate.LinkCount, candidate.OriginRevision,
            candidate.MatchCount)).ToArray() ?? Array.Empty<string>();

    /// <summary>Whether the captured candidate list is limited or lacks canonical inventory identity.</summary>
    public bool GapCandidatesLimited => _explicitGraph?.GapCandidatesLimited == true;

    /// <summary>A later authorized scan established a difference from the displayed document revision.</summary>
    public bool HasFreshnessEvidence => _freshness is not null;

    /// <summary>Localized relative path and revision evidence, not a live-file or semantic freshness claim.</summary>
    public string FreshnessEvidence => _freshness is { } observation
        ? string.Format(observation.Kind switch
        {
            SourceRevisionDifferenceKind.Changed => GraphCopy.RevisionChanged,
            SourceRevisionDifferenceKind.Missing => GraphCopy.RevisionMissing,
            _ => GraphCopy.RevisionAmbiguous
        }, observation.RelativePath, observation.DisplayedRevision, observation.ScannedRevision)
        : string.Empty;

    private void NotifyExplicitGraph()
    {
        this.RaisePropertyChanged(nameof(ExplicitGraph));
        this.RaisePropertyChanged(nameof(HasExplicitGraph));
        this.RaisePropertyChanged(nameof(GraphSummary));
        this.RaisePropertyChanged(nameof(GapCandidateEvidence));
        this.RaisePropertyChanged(nameof(GapCandidatesLimited));
        this.RaisePropertyChanged(nameof(HasFreshnessEvidence));
        this.RaisePropertyChanged(nameof(FreshnessEvidence));
    }

    private bool ObserveFreshness(SourceScanPresentation result)
    {
        if (_currentOpenedIdentity is not { } identity || identity.SourceId != result.SourceId)
            return false;
        // Only a new complete, explicitly bound scan can change the last complete observation.
        // Partial/unbound/foreign results establish nothing; source/document transitions clear separately.
        var grants = _presentation.Sources.Where(source => source.SourceId == identity.SourceId).Take(2).ToArray();
        if (result.Store?.Id != identity.WorkspaceId ||
            result.Scan.WorkspaceId != identity.WorkspaceId ||
            result.Scan.Status != ScanStatus.Complete ||
            result.SourceEpoch is not { } sourceEpoch ||
            !_presentation.IsCurrentSourceProjection(identity.SourceId, sourceEpoch, requireVisible: true) ||
            grants.Length != 1 || result.Scan.Grant is not { IsEnabled: true } scannedGrant ||
            scannedGrant.SourceId != identity.SourceId || !scannedGrant.SameVersion(grants[0]) ||
            !IsScanForSource(result.Scan, grants[0]) || !IsScanForSource(result.Scan, scannedGrant))
            return false;
        var next = SourceRevisionObservation.Observe(identity, result.Scan);
        if (Equals(next, _freshness)) return false;
        _freshness = next;
        return true;
    }

    /// <summary>Localized heading for the explicit incoming links panel.</summary>
    public string BacklinksHeading => Copy.BacklinksHeading;
    /// <summary>Localized action for opening one displayed incoming link.</summary>
    public string BacklinkOpenLabel => BacklinkResources.OpenLabel(_presentation.Language switch
    {
        UiLanguage.Deutsch => WorkspaceResources.GermanCulture,
        UiLanguage.English => WorkspaceResources.EnglishCulture,
        _ => throw new ArgumentOutOfRangeException(nameof(_presentation.Language))
    });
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
        OnSelectedSourceChanged(null);
        var scanChanged = _scan is not null;
        var documentChanged = _selectedDocument is not null;
        var lastScanChanged = _lastCompleteScan is not null;
        var errorChanged = _operationError is not null;
        var statusChanged = _documentStatus != DocumentStatusKind.Empty;
        _scan = null;
        _selectedDocument = null;
        InvalidateOpenHitProjection();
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
        if (scanChanged)
        {
            Publish(nameof(ScannedPreviewDocuments));
            Publish(nameof(CanChooseScannedDocument));
        }
        if (documentChanged) Publish(nameof(SelectedDocument));
        Publish(nameof(Backlinks));
        Publish(nameof(HasBacklinks));
        Publish(nameof(ExplicitGraph)); Publish(nameof(HasExplicitGraph)); Publish(nameof(GraphSummary)); Publish(nameof(GapCandidateEvidence)); Publish(nameof(GapCandidatesLimited));
        Publish(nameof(HasFreshnessEvidence)); Publish(nameof(FreshnessEvidence));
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
        // A newly published scan supersedes a pending open of the same source, even
        // before any graph exists. Other sources do not invalidate that request.
        if (result.SourceId is not null && _openHitRequestSourceId == result.SourceId)
        {
            Interlocked.Increment(ref _openHitRequestGeneration);
            _openHitRequestSourceId = null;
        }
        _browser?.ObserveComparisonScan(result);
        var freshnessChanged = ObserveFreshness(result);
        if (result.SourceId is not null && _selectedDocumentSourceId == result.SourceId)
        {
            // The explicit scan supersedes even a previously queued watcher observation.
            StopDocumentProjectionObservation();
            WithdrawLinkProjection(freshnessChanged);
        }
        else if (freshnessChanged)
            NotifyExplicitGraph();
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
        List<Exception>? failures = null;
        var ownsDocument = _selectedDocumentSourceId == sourceId;
        var backlinksChanged = (_backlinks.Count > 0 || _explicitGraph is not null || _freshness is not null) && (ownsDocument || _browser?.HasSource == true);
        var scanChanged = ownsDocument && _scan is not null;
        var documentChanged = ownsDocument && _selectedDocument is not null;
        var lastScanChanged = ownsDocument && _lastCompleteScan is not null;
        if (ownsDocument)
        {
            InvalidateOpenHitProjection();
            _scan = null;
            _selectedDocument = null;
            _selectedDocumentSourceId = null;
            _hasExplicitlyOpenedDocument = false;
            _lastCompleteScan = null;
            _bookmarks?.SetCurrentDocument(null);
        }
        _suppressBacklinkPublicationDuringRevocation = true;
        try { _browser?.OnSourceRevoked(sourceId); }
        catch (Exception error) { (failures ??= []).Add(error); }
        finally { _suppressBacklinkPublicationDuringRevocation = false; }
        void Publish(string property)
        {
            try { this.RaisePropertyChanged(property); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (scanChanged) Publish(nameof(Scan));
        if (ownsDocument) Publish(nameof(ScanSummary));
        if (documentChanged) Publish(nameof(SelectedDocument));
        if (backlinksChanged) { Publish(nameof(Backlinks)); Publish(nameof(HasBacklinks)); Publish(nameof(ExplicitGraph)); Publish(nameof(HasExplicitGraph)); Publish(nameof(GraphSummary)); Publish(nameof(GapCandidateEvidence)); Publish(nameof(GapCandidatesLimited)); Publish(nameof(HasFreshnessEvidence)); Publish(nameof(FreshnessEvidence)); }
        if (lastScanChanged) Publish(nameof(LastCompleteScan));
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Document revocation reset observers failed.", failures);
    }

    /// <summary>Applies a document opened by the bounded browser on its validated UI handoff.</summary>
    internal void ApplyBrowsedDocument(string sourceId, MarkdownDocument? document, OpenedSourceDocumentIdentity? identity)
    {
        if (!_uiDispatcher.CheckAccess())
            throw new InvalidOperationException("Browsed document projection must be committed on the UI thread.");
        if (_selectedDocumentSourceId != sourceId && document is null) return;
        var hadBacklinks = _backlinks.Count > 0 || _explicitGraph is not null || _freshness is not null;
        InvalidateOpenHitProjection();
        if (document is null)
        {
            _currentOpenedIdentity = null;
            _selectedDocumentSourceId = null;
            _hasExplicitlyOpenedDocument = false;
            SelectedDocument = null;
            if (hadBacklinks && !_suppressBacklinkPublicationDuringRevocation)
            {
                NotifyExplicitGraph();
                this.RaisePropertyChanged(nameof(Backlinks));
                this.RaisePropertyChanged(nameof(HasBacklinks));
            }
            return;
        }
        _selectedDocumentSourceId = sourceId;
        _hasExplicitlyOpenedDocument = true;
        _currentOpenedIdentity = identity;
        this.RaiseAndSetIfChanged(ref _selectedDocument, document, nameof(SelectedDocument));
        if (hadBacklinks)
        {
            NotifyExplicitGraph();
            this.RaisePropertyChanged(nameof(Backlinks));
            this.RaisePropertyChanged(nameof(HasBacklinks));
        }
    }

    /// <summary>Opens a selected search hit only after current workspace, source, grant, and revision checks.</summary>
    public Task<bool> OpenSelectedHitAsync(SearchHit hit, CancellationToken cancellationToken = default) =>
        OpenSelectedHitCoreAsync(hit, cancellationToken, null);

    // A citation must never silently open a different revision after a stale hit is reconciled.
    internal Task<bool> OpenReferencedSearchHitAsync(SearchHit hit, CancellationToken cancellationToken,
        Func<bool>? isReferenceCurrent = null) =>
        OpenSelectedHitCoreAsync(hit, cancellationToken, null, reconcileStale: false, isReferenceCurrent);

    private async Task<bool> OpenSelectedHitCoreAsync(SearchHit hit, CancellationToken token, WorkspaceOperationSession? session,
        bool reconcileStale = true, Func<bool>? isReferenceCurrent = null)
    {
        var requestGeneration = Interlocked.Increment(ref _openHitRequestGeneration);
        var referenceCurrent = true;
        var capture = await _uiDispatcher.InvokeAsync(() =>
        {
            referenceCurrent = isReferenceCurrent?.Invoke() ?? true;
            if (requestGeneration == Volatile.Read(ref _openHitRequestGeneration))
                _openHitRequestSourceId = hit.SourceId;
            var owner = _presentation.CaptureOwner();
            return (owner.Session, owner.Resources, owner.WorkspaceEpoch, SourceEpoch: _presentation.SourceEpoch(hit.SourceId),
                Scope: _captureOpenScope());
        });
        if (!referenceCurrent || capture.Session is null || capture.Resources is null || !ReferenceEquals(capture.Resources.Session, capture.Session) ||
            !_operations.CanApply(session, token)) return false;
        var opened = await _openSearchHit.ExecuteAsync(capture.Session, capture.Session.Id, hit, capture.Scope, token).ConfigureAwait(false);
        if (token.IsCancellationRequested || requestGeneration != Volatile.Read(ref _openHitRequestGeneration) ||
            !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) || !_operations.CanApply(session, token)) return false;
        if (opened.Disposition == OpenSearchHitDisposition.Opened && opened.Grant is { } grant && opened.Scan is { } scan && opened.Document is { } document)
        {
            if (opened.OpenedDocumentIdentity is not { } openedIdentity || !MatchesOpenedHit(openedIdentity, hit, capture.Session.Id, document))
                return false;
            IReadOnlyList<MarkdownBacklink> backlinks;
            MarkdownExplicitLinkGraph graph;
            ProjectionRevision[] inventory;
            try
            {
                var cached = capture.Session is IBacklinkIndex index
                    ? await index.ReadOriginsAsync(grant, scan, openedIdentity, token).ConfigureAwait(false) : null;
                backlinks = cached?.Select(origin => new MarkdownBacklink(origin.RelativePath, origin.Revision)).ToArray()
                    ?? await MarkdownBacklinkFinder.FindAsync(scan, capture.Session.Id, grant, openedIdentity, token)
                    .ConfigureAwait(false);
                graph = await Task.Run(() => MarkdownExplicitLinkGraphFinder.Find(scan,
                    capture.Session.Id, grant, openedIdentity, token), token).ConfigureAwait(false);
                inventory = await Task.Run(() => CaptureProjectionInventory(scan, token), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            if (token.IsCancellationRequested || requestGeneration != Volatile.Read(ref _openHitRequestGeneration) ||
                !_presentation.IsCurrent(capture.Session, capture.WorkspaceEpoch) || !_operations.CanApply(session, token)) return false;

            var committed = false;
            await _uiDispatcher.InvokeAsync(() =>
            {
                if (requestGeneration != Volatile.Read(ref _openHitRequestGeneration) || !_operations.CanApply(session, token) ||
                    !_presentation.IsSourceProjectionCurrent(capture.Resources, capture.Session,
                        hit.SourceId, capture.SourceEpoch, requireVisible: true) ||
                    !(isReferenceCurrent?.Invoke() ?? _isSelectedHit(hit)) ||
                    !_presentation.Sources.Any(source => source.SourceId == hit.SourceId && source.SameVersion(grant) && SourcePathRules.SamePath(source.Root, grant.Root))) return;
                SetScan(scan, false); _lastCompleteScan = scan;
                this.RaisePropertyChanged(nameof(LastCompleteScan));
                _backlinks = backlinks;
                _explicitGraph = graph;
                _freshness = null;
                SetExplicitlyOpenedDocument(hit.SourceId, document, opened.OpenedDocumentIdentity);
                ObserveDocumentProjection(capture.Session, capture.Resources, capture.WorkspaceEpoch, capture.SourceEpoch, grant, openedIdentity, inventory);
                _browser?.SetPresentedDocumentContext(openedIdentity, BuildCandidates(scan));
                NotifyExplicitGraph();
                this.RaisePropertyChanged(nameof(Backlinks)); this.RaisePropertyChanged(nameof(HasBacklinks)); committed = true;
            });
            return committed;
        }
        if (reconcileStale && opened.Disposition == OpenSearchHitDisposition.Stale && opened.Grant is { } stale &&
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

    private static bool MatchesOpenedHit(OpenedSourceDocumentIdentity identity, SearchHit hit, string workspaceId,
        MarkdownDocument document) =>
        string.Equals(identity.WorkspaceId, workspaceId, StringComparison.Ordinal) &&
        string.Equals(identity.SourceId, hit.SourceId, StringComparison.Ordinal) &&
        SourceDocumentPathRules.TryCanonicalizeNativeScanPath(hit.RelativePath, out var hitPath) &&
        string.Equals(identity.RelativePath, hitPath, StringComparison.Ordinal) &&
        string.Equals(identity.Revision, hit.Revision, StringComparison.Ordinal) &&
        string.Equals(document.RelativePath, hit.RelativePath, StringComparison.Ordinal);

    /// <summary>Opens the currently displayed backlink and forwards command cancellation to the browser path.</summary>
    public async Task OpenBacklinkAsync(MarkdownBacklink backlink, CancellationToken token)
    {
        if (backlink is null || !_backlinks.Any(item => ReferenceEquals(item, backlink)) ||
            _currentOpenedIdentity is not { } origin || _browser?.ActiveLinkContext is not { } context ||
            !string.Equals(context.WorkspaceId, origin.WorkspaceId, StringComparison.Ordinal) ||
            !string.Equals(context.SourceId, origin.SourceId, StringComparison.Ordinal) ||
            !string.Equals(context.OriginRelativePath, origin.RelativePath, StringComparison.Ordinal) ||
            !string.Equals(context.OriginRevision, origin.Revision, StringComparison.Ordinal) ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(backlink.RelativePath)) return;
        var matches = context.Candidates.Where(candidate =>
            string.Equals(candidate.RelativePath, backlink.RelativePath, StringComparison.Ordinal)).ToArray();
        if (matches.Length != 1 || !IsSha256Revision(backlink.Revision)) return;
        var owner = _presentation.CaptureOwner();
        var sourceEpoch = _presentation.SourceEpoch(origin.SourceId);
        if (owner.Session is null || owner.Resources is null || owner.Session.Id != origin.WorkspaceId ||
            owner.WorkspaceEpoch != context.WorkspaceEpoch ||
            sourceEpoch != context.SourceEpoch || !_presentation.IsCurrent(owner.Session, owner.WorkspaceEpoch) ||
            !_presentation.IsSourceProjectionCurrent(owner.Resources, owner.Session,
                origin.SourceId, sourceEpoch, requireVisible: true)) return;
        await _browser.OpenBacklinkAsync(
            new MarkdownBacklinkProposal(context, matches[0], backlink.Revision), token).ConfigureAwait(false);
    }

    private static IReadOnlyList<MarkdownDocumentCandidate> BuildCandidates(MarkdownScanResult scan) =>
        Array.AsReadOnly(scan.Documents.Select(document =>
                SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var path)
                    ? new MarkdownDocumentCandidate(path, System.Text.Encoding.UTF8.GetByteCount(document.Content))
                    : null)
            .Where(candidate => candidate is not null).Cast<MarkdownDocumentCandidate>().ToArray());

    private static bool IsSha256Revision(string revision) => revision is { Length: 64 } && revision.All(character =>
        character is >= '0' and <= '9' or >= 'a' and <= 'f');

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
        this.RaisePropertyChanged(nameof(ScannedPreviewDocuments));
        this.RaisePropertyChanged(nameof(CanChooseScannedDocument));
        if (selectFirstDocument && value?.Status == ScanStatus.Complete) SelectedDocument = value.Documents.FirstOrDefault();
    }

    internal void ApplyBookmarkedDocument(BookmarkReference reference, MarkdownDocument document)
    {
        if (!_uiDispatcher.CheckAccess()) throw new InvalidOperationException("Bookmark document projection must be committed on the UI thread.");
        var hadBacklinks = _backlinks.Count > 0 || _explicitGraph is not null || _freshness is not null;
        InvalidateOpenHitProjection();
        _browser?.InvalidateDocumentNavigation();
        _selectedDocumentSourceId = reference.SourceId;
        _hasExplicitlyOpenedDocument = true;
        this.RaiseAndSetIfChanged(ref _selectedDocument, document, nameof(SelectedDocument));
        if (hadBacklinks)
        {
            NotifyExplicitGraph();
            this.RaisePropertyChanged(nameof(Backlinks));
            this.RaisePropertyChanged(nameof(HasBacklinks));
        }
    }

    internal void ClearForBookmarkFailure(BookmarkReference reference)
    {
        if (!_uiDispatcher.CheckAccess()) throw new InvalidOperationException("Bookmark document reset must be committed on the UI thread.");
        if (_selectedDocumentSourceId != reference.SourceId || _selectedDocument?.RelativePath != reference.RelativePath) return;
        var hadBacklinks = _backlinks.Count > 0 || _explicitGraph is not null || _freshness is not null;
        InvalidateOpenHitProjection();
        _browser?.InvalidateDocumentNavigation();
        _selectedDocumentSourceId = null;
        _hasExplicitlyOpenedDocument = false;
        this.RaiseAndSetIfChanged(ref _selectedDocument, null, nameof(SelectedDocument));
        _bookmarks?.SetCurrentDocument(null);
        if (hadBacklinks)
        {
            NotifyExplicitGraph();
            this.RaisePropertyChanged(nameof(Backlinks));
            this.RaisePropertyChanged(nameof(HasBacklinks));
        }
    }

    private void InvalidateOpenHitProjection()
    {
        StopDocumentProjectionObservation();
        SetLinkProjectionWithdrawn(false);
        InvalidateEditorDraft();
        Interlocked.Increment(ref _openHitRequestGeneration);
        _openHitRequestSourceId = null;
        _backlinks = Array.Empty<MarkdownBacklink>();
        _explicitGraph = null;
        _freshness = null;
        _currentOpenedIdentity = null;
    }

    private void SetExplicitlyOpenedDocument(string sourceId, MarkdownDocument document, OpenedSourceDocumentIdentity? identity = null)
    {
        StopDocumentProjectionObservation();
        SetLinkProjectionWithdrawn(false);
        InvalidateEditorDraft();
        _browser?.InvalidateDocumentNavigation();
        _selectedDocumentSourceId = sourceId;
        _hasExplicitlyOpenedDocument = true;
        _currentOpenedIdentity = identity;
        this.RaiseAndSetIfChanged(ref _selectedDocument, document, nameof(SelectedDocument));
        _bookmarks?.SetCurrentDocument(identity);
    }
}
