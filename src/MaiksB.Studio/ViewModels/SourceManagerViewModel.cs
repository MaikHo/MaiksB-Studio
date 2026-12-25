using MaiksB.Studio.Localization;
using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Runtime.ExceptionServices;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns source selection, import, reconciliation, revocation and retryable cleanup presentation.</summary>
public sealed partial class SourceManagerViewModel : ReactiveObject, IActivatableViewModel
{
    /// <summary>Safe source-operation failure categories without exception details.</summary>
    public enum SourceOperationError
    {
        /// <summary>A safe, expected source-operation failure.</summary>
        Expected,
        /// <summary>An unexpected failure with details withheld from the UI.</summary>
        Unexpected
    }

    private readonly ImportMarkdownSource _import;
    private readonly RevokeSource _revoke;
    private readonly ChangeSourceAccessMode _changeAccess;
    private readonly WorkspacePresentationContext _workspace;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly IProgress<string>? _scanProgress;
    private readonly Action<SourceScanPresentation> _publishScan;
    private readonly Action<string> _sourceRevoked;
    private SourceGrant? _selectedSource;
    private PendingAccessChange? _pendingAccess;
    private CancellationTokenSource _workspaceImportLifetime = new();
    private string? _pendingIndexSourceId;
    private Func<WorkspaceCopy, string>? _statusText;
    private SourceOperationError? _operationError;

    internal SourceManagerViewModel(ImportMarkdownSource import, RevokeSource revoke, ChangeSourceAccessMode changeAccess,
        WorkspacePresentationContext workspace, WorkspaceOperationLifecycle operations,
        IUiDispatcher dispatcher, Action<SourceScanPresentation> publishScan, Action<string> sourceRevoked,
        IProgress<string>? scanProgress = null)
    {
        _import = import ?? throw new ArgumentNullException(nameof(import));
        _revoke = revoke ?? throw new ArgumentNullException(nameof(revoke));
        _changeAccess = changeAccess ?? throw new ArgumentNullException(nameof(changeAccess));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _publishScan = publishScan ?? throw new ArgumentNullException(nameof(publishScan));
        _sourceRevoked = sourceRevoked ?? throw new ArgumentNullException(nameof(sourceRevoked));
        _scanProgress = scanProgress;
        _operations.CancellationCallbackFailed += ReportCancellationCallbackFailure;

        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        var hasSelection = this.WhenAnyValue(owner => owner.SelectedSource).Select(source => source is not null);
        var hasCleanup = this.WhenAnyValue(owner => owner.HasPendingRevocationCleanup);
        ImportSourceCommand = ReactiveCommand.CreateFromTask(token => ImportFromPickerAsync(token, SourceFormats.Markdown), idle);
        ImportTextCommand = ReactiveCommand.CreateFromTask(token => ImportFromPickerAsync(token, SourceFormats.MarkdownAndText), idle);
        ReindexCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync(
            (ct, session) => ReindexCoreAsync(ct, session), token), idle.CombineLatest(hasSelection, (a, b) => a && b));
        RevokeCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync(
            (ct, session) => RevokeSelectedCoreAsync(ct, session), token), idle.CombineLatest(hasSelection, (a, b) => a && b));
        RetryRevocationCleanupCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync(
            (ct, session) => RetryCleanupCoreAsync(ct, session), token), idle.CombineLatest(hasCleanup, (a, b) => a && b));

        var canChange = this.WhenAnyValue(owner => owner.CanChangeAccessMode);
        var pending = this.WhenAnyValue(owner => owner.HasPendingAccessChange);
        PrepareAccessModeCommand = ReactiveCommand.Create(PrepareAccessMode, idle.CombineLatest(canChange, (a, b) => a && b));
        ConfirmAccessModeCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync(ConfirmAccessModeAsync, token),
            idle.CombineLatest(pending, (a, b) => a && b));
        CancelAccessModeCommand = ReactiveCommand.Create(ClearPendingAccess, pending);

        this.WhenActivated(disposables =>
        {
            Disposable.Create(ClearPendingAccess).DisposeWith(disposables);
            _backgroundObservationActive = true;
            BindSelectedReconciliation();
            Disposable.Create(() =>
            {
                _backgroundObservationActive = false;
                ReleaseSelectedReconciliation();
            }).DisposeWith(disposables);
            _workspace.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ => RaiseLocalizedProperties())
                .DisposeWith(disposables);
        });
    }

    /// <summary>ReactiveUI activation owner for presentation subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();
    /// <summary>Native folder-picker interaction used by explicit source import.</summary>
    public Interaction<SourcePickerRequest, FolderPickerOperation> PickFolder { get; } = new();
    /// <summary>The shared window operation lifecycle.</summary>
    public WorkspaceOperationLifecycle Operations => _operations;
    /// <summary>Immutable visible source snapshot from the shared workspace owner.</summary>
    public IReadOnlyList<SourceGrant> Sources => _workspace.Sources;
    /// <summary>Disabled grants whose derived index cleanup may be retried.</summary>
    public ObservableCollection<SourceGrant> PendingRevocationCleanup { get; } = new();
    /// <summary>Whether disabled-source cleanup remains pending.</summary>
    public bool HasPendingRevocationCleanup => PendingRevocationCleanup.Count != 0;
    /// <summary>Currently selected authorized source for reindex or revocation.</summary>
    public SourceGrant? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (_selectedSource == value) return;
            ClearPendingAccess();
            this.RaiseAndSetIfChanged(ref _selectedSource, value);
            BindSelectedReconciliation();
            RaiseAccessModeProperties();
        }
    }

    /// <summary>Whether an active selected grant has the separate local mode-change capability.</summary>
    public bool CanChangeAccessMode => _selectedSource is { IsEnabled: true } grant &&
        _workspace.CaptureOwner() is { Session: ISourceAccessModeStore, Resources: not null } &&
        Enum.IsDefined(grant.AccessMode) && _workspace.Sources.Contains(grant) &&
        (grant.AccessMode == SourceAccessMode.ReadWrite || !_workspace.IsSourceExcluded(grant.SourceId));
    /// <summary>Whether to display the mode of the currently selected source.</summary>
    public bool HasSelectedSource => _selectedSource is not null;

    /// <summary>Visible localized mode of the selected source.</summary>
    public string SelectedAccessModeLabel => _selectedSource?.AccessMode switch
    {
        SourceAccessMode.ReadOnly => German ? "Zugriff: Nur lesen" : "Access: Read-only",
        SourceAccessMode.ReadWrite => German ? "Zugriff: Lesen und Schreiben" : "Access: Read/write",
        _ => German ? "Keine Quelle ausgewählt" : "No source selected"
    };
    /// <summary>Localized action; pressing this alone does not grant anything.</summary>
    public string PrepareAccessModeLabel => _selectedSource?.AccessMode == SourceAccessMode.ReadWrite
        ? German ? "Schreibfreigabe widerrufen" : "Revoke write access"
        : German ? "Schreibfreigabe vorbereiten" : "Prepare write access";
    /// <summary>Whether a second, explicit confirmation is pending for this exact source.</summary>
    public bool HasPendingAccessChange => _pendingAccess is not null;
    /// <summary>Names the target and consequence before a separate confirmation.</summary>
    public string AccessConfirmationText => _pendingAccess is not { } pending ? string.Empty :
        pending.Mode == SourceAccessMode.ReadWrite
            ? German ? $"Schreibfreigabe für {pending.Grant.Root} erteilen? Künftige explizite Dateiänderungen können Originaldateien verändern. Kein automatischer KI-, MCP- oder Git-Zugriff."
                     : $"Allow writing to {pending.Grant.Root}? Future explicit file edits may change original files. No automatic AI, MCP or Git access."
            : German ? $"Schreibfreigabe für {pending.Grant.Root} widerrufen? Der Lesezugriff bleibt bestehen."
                     : $"Revoke write access to {pending.Grant.Root}? Read access remains.";
    /// <summary>Localized explicit confirmation action.</summary>
    public string ConfirmAccessModeLabel => German ? "Bestätigen" : "Confirm";
    /// <summary>Localized cancellation action with no persistence effect.</summary>
    public string CancelAccessModeLabel => German ? "Abbrechen" : "Cancel";
    private bool German => _workspace.Language == UiLanguage.Deutsch;
    /// <summary>Prepares one source-bound confirmation without touching persistence.</summary>
    public ReactiveCommand<Unit, Unit> PrepareAccessModeCommand { get; }
    /// <summary>Commits only the still-current, explicitly confirmed target.</summary>
    public ReactiveCommand<Unit, Unit> ConfirmAccessModeCommand { get; }
    /// <summary>Discards the staged confirmation.</summary>
    public ReactiveCommand<Unit, Unit> CancelAccessModeCommand { get; }
    /// <summary>Safe source-operation failure category.</summary>
    public SourceOperationError? OperationError { get => _operationError; private set { if (_operationError == value) return; this.RaiseAndSetIfChanged(ref _operationError, value); this.RaisePropertyChanged(nameof(HasOperationError)); this.RaisePropertyChanged(nameof(OperationErrorMessage)); } }
    /// <summary>Whether a safe source-operation error should be shown.</summary>
    public bool HasOperationError => OperationError.HasValue;
    /// <summary>Localized safe source-operation failure text.</summary>
    public string OperationErrorMessage => OperationError.HasValue ? Copy.ScanFailed : string.Empty;
    /// <summary>Localized status for source import, indexing, revocation, and cleanup.</summary>
    public string Status => _statusText?.Invoke(Copy) ?? string.Empty;
    /// <summary>Localized heading for the source list.</summary>
    public string SourcesLabel => Copy.Sources;
    /// <summary>Localized action to choose and import a source folder.</summary>
    public string ImportLabel => Copy.ImportFolder;
    /// <summary>One explicit folder choice, never retained for later imports.</summary>
    public ReactiveCommand<Unit, Unit> ImportTextCommand { get; }
    /// <summary>Only workspace-bound imports can authorize text.</summary>
    public bool CanImportText => _workspace.CaptureOwner().Session is IVersionedSourceGrantStore;
    /// <summary>Localized format-specific import action.</summary>
    public string ImportTextLabel => _workspace.Language == UiLanguage.Deutsch
        ? "Ordner mit Markdown und TXT freigeben" : "Allow Markdown and TXT in a folder";
    /// <summary>Localized source trust reminder shown before the native folder picker.</summary>
    public string SourceTrustNotice => Copy.SourceTrustNotice;
    /// <summary>Localized action to reconcile the selected source.</summary>
    public string ReindexLabel => Copy.Reindex;
    /// <summary>Localized action to revoke the selected source.</summary>
    public string RevokeLabel => Copy.Revoke;
    /// <summary>Localized action to retry pending index cleanup.</summary>
    public string RetryCleanupLabel => Copy.RetryCleanup;
    /// <summary>Localized action to cancel the active window operation.</summary>
    public string CancelLabel => Copy.CancelImport;
    private WorkspaceCopy Copy => _workspace.Copy;

    /// <summary>Starts an explicit folder selection and source import.</summary>
    public ReactiveCommand<Unit, Unit> ImportSourceCommand { get; }
    /// <summary>Reconciles the selected source through the Core use case.</summary>
    public ReactiveCommand<Unit, Unit> ReindexCommand { get; }
    /// <summary>Revokes the selected source and drains its owner before cleanup.</summary>
    public ReactiveCommand<Unit, Unit> RevokeCommand { get; }
    /// <summary>Retries cleanup for already disabled grants.</summary>
    public ReactiveCommand<Unit, Unit> RetryRevocationCleanupCommand { get; }

    internal void ApplyWorkspaceAdoption(WorkspaceOpenPresentation opened)
    {
        RotateWorkspaceImportLifetime();
        ClearPendingAccess();
        var selectionChanged = _selectedSource is not null;
        _selectedSource = null;
        ReleaseSelectedReconciliation(notify: false);
        _pendingIndexSourceId = null;
        var errorChanged = _operationError.HasValue;
        _operationError = null;
        _statusText = opened.RevocationCleanupStateUnknown && opened.RevocationCleanupCandidates.Count > 0
            ? copy => copy.RevocationIndexUnknown
            : copy => copy.WorkspaceLabel + ": " + Path.GetFileName(opened.Root);
        PendingRevocationCleanup.Clear();
        foreach (var grant in opened.RevocationCleanupCandidates) PendingRevocationCleanup.Add(grant);

        List<Exception>? failures = null;
        void Publish(Action notification)
        {
            try { notification(); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }

        Publish(() => this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup)));
        if (selectionChanged) Publish(() => this.RaisePropertyChanged(nameof(SelectedSource)));
        if (errorChanged)
        {
            Publish(() => this.RaisePropertyChanged(nameof(OperationError)));
            Publish(() => this.RaisePropertyChanged(nameof(HasOperationError)));
            Publish(() => this.RaisePropertyChanged(nameof(OperationErrorMessage)));
        }
        Publish(() => this.RaisePropertyChanged(nameof(Status)));
        Publish(() => this.RaisePropertyChanged(nameof(BackgroundIndexStatus)));
        Publish(() => this.RaisePropertyChanged(nameof(Sources)));
        Publish(() => this.RaisePropertyChanged(nameof(CanImportText)));
        Publish(RaiseAccessModeProperties);

        if (failures is null) return;
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException("Multiple source manager workspace observers failed.", failures);
    }

    internal void ConfirmIndexed(SourceIndexedPresentation indexed)
    {
        if (!_workspace.IsCurrent(indexed.Store, indexed.WorkspaceEpoch) ||
            !_workspace.IsSourceProjectionCurrent(indexed.Resources, indexed.Store, indexed.SourceId,
                indexed.SourceEpoch, requireVisible: true) || _pendingIndexSourceId != indexed.SourceId) return;
        _pendingIndexSourceId = null;
        SetStatus(copy => copy.IndexRefreshed);
    }

    /// <summary>Imports one explicit folder through the existing Core use case.</summary>
    public Task ImportFolderAsync(string folder, CancellationToken cancellationToken = default) =>
        ImportFolderCoreAsync(folder, cancellationToken, operationSession: null);

    /// <summary>Reconciles the selected source using the current authorized owner.</summary>
    public Task ReindexAsync(CancellationToken cancellationToken = default) =>
        ReindexCoreAsync(cancellationToken, session: null);

    /// <summary>Revokes the selected grant and lets its resource owner drain before index cleanup.</summary>
    public Task RevokeSelectedSourceAsync(CancellationToken cancellationToken = default) =>
        RevokeSelectedCoreAsync(cancellationToken, session: null);

    /// <summary>Stops and awaits watcher work held by the currently adopted resources.</summary>
    public async Task DisposeWatchersAsync()
    {
        var owner = await OnUiAsync(() => _workspace.CaptureOwner().Resources);
        if (owner is not null) await owner.StopWatchersAsync().ConfigureAwait(false);
    }

    private Task ImportFromPickerAsync(CancellationToken commandToken, SourceFormats formats) => RunOperationAsync(async (token, session) =>
    {
        var capture = await OnUiAsync(() => CaptureImport(token));
        using (capture)
        {
            try
            {
                var folder = await _operations.PickFolderAsync(
                    async () => await PickFolder.Handle(new SourcePickerRequest(token)), token, session.Token);
                token.ThrowIfCancellationRequested();
                if (folder is null || !_workspace.IsCurrent(capture.Store, capture.Epoch)) return;
                await ImportFolderCoreAsync(folder, token, session, capture, formats);
            }
            catch (OperationCanceledException) when (capture.Token.IsCancellationRequested)
            {
                if (token.IsCancellationRequested && session.UserRequestedCancellation && _workspace.IsCurrent(capture.Store, capture.Epoch))
                {
                    await OnUiAsync(() =>
                    {
                        _publishScan(new SourceScanPresentation(new MarkdownScanResult(ScanStatus.Cancelled, []),
                            null, capture.Store, capture.Epoch, null, session, token, AllowCancelledToken: true));
                        SetStatus(copy => copy.ScanCancelled);
                    });
                }
            }
            catch (Exception error)
            {
                if (!_workspace.IsCurrent(capture.Store, capture.Epoch)) return;
                await OnUiAsync(() =>
                {
                    _publishScan(new SourceScanPresentation(new MarkdownScanResult(ScanStatus.Failed, []), null,
                        capture.Store, capture.Epoch, null, session, token));
                    SetStatus(copy => copy.ScanFailed);
                });
                ReportError(Classify(error), session, token, capture.Epoch, capture.Store);
            }
        }
    }, commandToken);

    private async Task ImportFolderCoreAsync(string folder, CancellationToken operationToken,
        WorkspaceOperationSession? operationSession, ImportCapture? suppliedCapture = null,
        SourceFormats formats = SourceFormats.Markdown)
    {
        var capture = suppliedCapture ?? await OnUiAsync(() => CaptureImport(operationToken));
        var ownsCapture = suppliedCapture is null;
        try
        {
            var result = await _import.ExecuteAsync(capture.Store?.Id, capture.Store is null ? null : capture.Root,
                folder, capture.Store, capture.Store, capture.Token, _scanProgress, formats).ConfigureAwait(false);
            if (!CanApplyImport(operationSession, operationToken, capture.Token) || !_workspace.IsCurrent(capture.Store, capture.Epoch)) return;
            var root = Path.GetFullPath(folder);
            await OnUiAsync(() =>
            {
                if (!CanApplyImport(operationSession, operationToken, capture.Token) || !_workspace.IsCurrent(capture.Store, capture.Epoch)) return;
                int? sourceEpoch = null;
                if (result.SourceId is not null && capture.Store is not null)
                {
                    var grant = result.Grant ?? new SourceGrant(result.SourceId, root, true);
                    if (_workspace.AddVisibleSource(grant)) this.RaisePropertyChanged(nameof(Sources));
                    _workspace.TryAddReconciler(grant);
                    sourceEpoch = _workspace.SourceEpoch(grant.SourceId);
                }
                _pendingIndexSourceId = result.Disposition is SourceImportDisposition.GrantCommittedIndexPending or SourceImportDisposition.GrantCommittedIndexUnexpectedFailure
                    ? result.SourceId : null;
                if (result.Disposition == SourceImportDisposition.GrantCommittedIndexPending)
                {
                    SetStatus(copy => copy.IndexPending);
                    return;
                }
                if (result.Disposition == SourceImportDisposition.GrantCommittedIndexUnexpectedFailure)
                {
                    SetStatus(copy => copy.IndexUnexpected);
                    return;
                }

                var statusOnly = IsStatusOnlyImport(operationSession, operationToken, capture.Token);
                if (statusOnly && result.SourceId is not null && result.ScanStatus == ScanStatus.Complete)
                {
                    SetStatus(copy => copy.ImportIndexedNoPreview);
                    return;
                }

                var scan = new MarkdownScanResult(statusOnly ? ScanStatus.Cancelled : result.ScanStatus,
                    statusOnly ? Array.Empty<MarkdownDocument>() : result.Documents,
                    result.Disposition == SourceImportDisposition.OverlapRejected ? "workspace-source-overlap" : null,
                    !statusOnly && result.ScanStatus == ScanStatus.Complete ? root : null);
                _publishScan(new SourceScanPresentation(scan, result.SourceId, capture.Store, capture.Epoch,
                    sourceEpoch, operationSession, operationToken, AllowCancelledToken: statusOnly));
                if (statusOnly)
                {
                    SetStatus(null);
                    return;
                }
                SetStatus(result.ScanStatus switch
                {
                    ScanStatus.Complete => null,
                    ScanStatus.Incomplete => copy => copy.ScanIncomplete,
                    ScanStatus.Unreachable => copy => copy.ScanUnreachable,
                    ScanStatus.Excluded => copy => copy.ScanExcluded,
                    ScanStatus.Cancelled => copy => copy.ScanCancelled,
                    _ => copy => copy.ScanFailed
                });
            });
        }
        finally { if (ownsCapture) capture.Dispose(); }
    }

    private async Task ReindexCoreAsync(CancellationToken token, WorkspaceOperationSession? session)
    {
        var captured = await OnUiAsync(() =>
        {
            var owner = _workspace.CaptureOwner();
            var grant = SelectedSource;
            return (Grant: grant, Store: owner.Session, Resources: owner.Resources, Epoch: owner.WorkspaceEpoch,
                SourceEpoch: grant is null ? 0 : _workspace.SourceEpoch(grant.SourceId));
        });
        if (captured.Grant is null || captured.Store is null || captured.Resources is null || !ReferenceEquals(captured.Resources.Session, captured.Store)) return;
        var reconciler = _workspace.ReconcilerForCurrentOwner(captured.Resources, captured.Grant);
        if (reconciler is null)
        {
            await SetReconciliationStatusAsync(copy => copy.ScanUnreachable, captured, session, token, true);
            return;
        }
        var result = await reconciler.ReconcileAsync(captured.Grant, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!_workspace.IsCurrent(captured.Store, captured.Epoch) || !_operations.CanApply(session, token)) return;
        if (result.Disposition == SourceReconciliationDisposition.Indexed && result.Scan is { } scan)
        {
            await OnUiAsync(() =>
            {
                if (!_workspace.IsCurrent(captured.Store, captured.Epoch) ||
                    !_workspace.IsSourceProjectionCurrent(captured.Resources, captured.Store, captured.Grant.SourceId,
                        captured.SourceEpoch, requireVisible: false) || !_operations.CanApply(session, token)) return;
                _publishScan(new SourceScanPresentation(scan, captured.Grant.SourceId, captured.Store, captured.Epoch,
                    captured.SourceEpoch, session, token));
                if (captured.Grant.SourceId == _pendingIndexSourceId) _pendingIndexSourceId = null;
                SetStatus(null);
            });
            return;
        }
        var status = GetReconciliationStatus(result);
        if (status is not null) await SetReconciliationStatusAsync(status, captured, session, token, false);
    }

    private async Task SetReconciliationStatusAsync(Func<WorkspaceCopy, string> message,
        (SourceGrant? Grant, IWorkspaceSession? Store, IWorkspaceResources? Resources, int Epoch, int SourceEpoch) capture,
        WorkspaceOperationSession? session, CancellationToken token, bool allowUnavailable)
    {
        await OnUiAsync(() =>
        {
            if (capture.Grant is null || capture.Store is null || capture.Resources is null ||
                !_workspace.IsCurrent(capture.Store, capture.Epoch) || !_operations.CanApply(session, token) ||
                !_workspace.IsSourceProjectionCurrent(capture.Resources, capture.Store, capture.Grant.SourceId,
                    capture.SourceEpoch, requireVisible: false, allowUnavailable: allowUnavailable) ||
                SelectedSource?.SourceId != capture.Grant.SourceId) return;
            SetStatus(message);
        });
    }

    private void PrepareAccessMode()
    {
        ClearPendingAccess();
        if (!CanChangeAccessMode || !_operations.IsActive || _selectedSource is not { } grant) return;
        var owner = _workspace.CaptureOwner();
        if (owner.Session is null || owner.Resources is null || _operations.CurrentSession is not { } operationSession ||
            !_workspace.IsSourceProjectionCurrent(owner.Resources, owner.Session, grant.SourceId,
                _workspace.SourceEpoch(grant.SourceId), requireVisible: true, allowUnavailable: true)) return;
        _pendingAccess = new(owner, operationSession, grant, _workspace.SourceEpoch(grant.SourceId),
            grant.AccessMode == SourceAccessMode.ReadOnly ? SourceAccessMode.ReadWrite : SourceAccessMode.ReadOnly);
        RaiseAccessModeProperties();
    }

    private void ClearPendingAccess()
    {
        if (_pendingAccess is null) return;
        _pendingAccess = null;
        RaiseAccessModeProperties();
    }

    private void RaiseAccessModeProperties()
    {
        this.RaisePropertyChanged(nameof(CanChangeAccessMode));
        this.RaisePropertyChanged(nameof(HasSelectedSource));
        this.RaisePropertyChanged(nameof(SelectedAccessModeLabel));
        this.RaisePropertyChanged(nameof(PrepareAccessModeLabel));
        this.RaisePropertyChanged(nameof(HasPendingAccessChange));
        this.RaisePropertyChanged(nameof(AccessConfirmationText));
        this.RaisePropertyChanged(nameof(ConfirmAccessModeLabel));
        this.RaisePropertyChanged(nameof(CancelAccessModeLabel));
    }

    private async Task ConfirmAccessModeAsync(CancellationToken token, WorkspaceOperationSession session)
    {
        var pending = _pendingAccess;
        ClearPendingAccess();
        if (pending is null || pending.OperationSession != session || SelectedSource != pending.Grant ||
            pending.Owner.Session is not { } store || pending.Owner.Resources is not { } owner ||
            !_workspace.IsCurrent(store, pending.Owner.WorkspaceEpoch) ||
            !_workspace.IsSourceProjectionCurrent(owner, store, pending.Grant.SourceId, pending.SourceEpoch,
                requireVisible: true, allowUnavailable: true) ||
            !WorkspaceId.TryParse(store.Id, out var workspaceId)) return;
        using var protection = _operations.TryBeginShutdownProtectedOperation();
        if (protection is null) return;
        using var capture = CaptureImport(token);
        // Invalidate all old projections immediately. Neither a pending confirmation nor a late result
        // is write authority. Failure leaves this source hidden until an explicit workspace reopen.
        var epoch = _workspace.BeginSourceRevocation(pending.Grant.SourceId);
        _workspace.RemoveVisibleSource(pending.Grant.SourceId);
        this.RaisePropertyChanged(nameof(Sources));
        SelectedSource = null;
        _sourceRevoked(pending.Grant.SourceId);

        bool Current() => _workspace.IsCurrent(store, pending.Owner.WorkspaceEpoch) &&
            _workspace.SourceEpoch(pending.Grant.SourceId) == epoch && _operations.CanApply(session, capture.Token);
        var result = await _changeAccess.ExecuteAsync(workspaceId, store, owner, pending.Grant, pending.Mode,
            explicitlyConfirmed: true, Current, capture.Token).ConfigureAwait(false);
        await OnUiAsync(() =>
        {
            if (!_workspace.IsCurrent(store, pending.Owner.WorkspaceEpoch) ||
                _workspace.SourceEpoch(pending.Grant.SourceId) != epoch || !CanApplyRevocation(session)) return;
            if (result.Disposition == SourceAccessChangeDisposition.Applied && result.Grant is { } updated &&
                _operations.CanApply(session, capture.Token))
            {
                _workspace.SetSourceRevocationState(updated.SourceId, false, true);
                if (_workspace.AddVisibleSource(updated)) this.RaisePropertyChanged(nameof(Sources));
                SelectedSource = updated;
                SetStatus(copy => _workspace.Language == UiLanguage.Deutsch
                    ? "Quellenzugriffsmodus gespeichert." : "Source access mode saved.");
            }
            else
                SetStatus(copy => _workspace.Language == UiLanguage.Deutsch
                    ? "Zugriffsmodus nicht sicher bestätigt. Arbeitsbereich erneut öffnen."
                    : "Access mode not safely confirmed. Reopen the workspace.");
        });
    }

    private sealed record PendingAccessChange(WorkspaceOwnerCapture Owner, WorkspaceOperationSession OperationSession,
        SourceGrant Grant, int SourceEpoch, SourceAccessMode Mode);

    private async Task RevokeSelectedCoreAsync(CancellationToken token, WorkspaceOperationSession? session)
    {
        var grant = await OnUiAsync(() => SelectedSource);
        if (grant is null) return;
        var owner = _workspace.CaptureOwner();
        if (owner.Session is null || owner.Resources is null) return;
        _workspace.BeginSourceRevocation(grant.SourceId);
        await ExecuteRevocationAsync(grant, owner.Session, owner.Resources, owner.WorkspaceEpoch, session, token).ConfigureAwait(false);
    }

    private async Task RetryCleanupCoreAsync(CancellationToken token, WorkspaceOperationSession? session)
    {
        var owner = _workspace.CaptureOwner();
        if (owner.Session is null || owner.Resources is null) return;
        var grants = await OnUiAsync(() => PendingRevocationCleanup.ToArray());
        foreach (var grant in grants)
        {
            token.ThrowIfCancellationRequested();
            if (!_workspace.IsCurrent(owner.Session, owner.WorkspaceEpoch)) return;
            _workspace.BeginSourceRevocation(grant.SourceId);
            await ExecuteRevocationAsync(grant, owner.Session, owner.Resources, owner.WorkspaceEpoch, session, token).ConfigureAwait(false);
        }
        await OnUiAsync(() => { if (PendingRevocationCleanup.Count > 0) SetStatus(copy => copy.RevocationPending); });
    }

    private async Task<SourceRevocationResult> ExecuteRevocationAsync(SourceGrant grant, IWorkspaceSession store,
        IWorkspaceResources owner, int epoch, WorkspaceOperationSession? session, CancellationToken token)
    {
        var result = await _revoke.ExecuteAsync(store, owner, grant, state => OnUiAsync(() =>
        {
            if (!_workspace.IsCurrent(store, epoch) || !CanApplyRevocation(session)) return;
            HideRevokedSource(grant, state);
        }), token).ConfigureAwait(false);

        await OnUiAsync(() =>
        {
            if (!_workspace.IsCurrent(store, epoch) || !CanApplyRevocation(session)) return;
            var committed = result.CommitState is SourceRevocationCommitState.Confirmed or SourceRevocationCommitState.AlreadyDisabled or SourceRevocationCommitState.Unknown;
            if (committed || result.CleanupState == SourceRevocationCleanupState.SkippedAfterReauthorization)
            {
                if (committed && (result.PresentationBoundaryFailed || !PendingRevocationCleanup.Any(item => item.SourceId == grant.SourceId)))
                    HideRevokedSource(grant, result.CommitState);
                switch (result.CleanupState)
                {
                    case SourceRevocationCleanupState.Completed:
                    case SourceRevocationCleanupState.SkippedAfterReauthorization:
                        RemovePending(grant.SourceId);
                        SetStatus(result.CleanupState == SourceRevocationCleanupState.SkippedAfterReauthorization
                            ? copy => copy.RevocationReauthorized
                            : result.FailureKind == SourceRevocationFailureKind.Unexpected || result.PresentationBoundaryFailed
                                ? copy => copy.RevocationUnexpectedComplete : copy => copy.RevocationComplete);
                        _workspace.SetSourceRevocationState(grant.SourceId, false, false);
                        break;
                    case SourceRevocationCleanupState.Pending:
                    case SourceRevocationCleanupState.QuiescenceUnconfirmed:
                        AddPending(grant);
                        SetStatus(result.FailureKind == SourceRevocationFailureKind.Unexpected || result.PresentationBoundaryFailed ||
                                  result.CleanupState == SourceRevocationCleanupState.QuiescenceUnconfirmed
                            ? copy => copy.RevocationUnexpected : copy => copy.RevocationPending);
                        break;
                    default:
                        SetStatus(copy => copy.RevocationUnknown);
                        _workspace.SetSourceRevocationState(grant.SourceId, true, false);
                        break;
                }
                return;
            }
            _workspace.SetSourceRevocationState(grant.SourceId, false, true);
            SetStatus(result.FailureKind switch
            {
                SourceRevocationFailureKind.Cancelled => copy => copy.RevocationCancelled,
                SourceRevocationFailureKind.Unexpected => copy => copy.RevocationUnexpected,
                _ => copy => copy.RevocationFailed
            });
        });
        return result;
    }

    private void HideRevokedSource(SourceGrant grant, SourceRevocationCommitState state)
    {
        var removed = _workspace.RemoveVisibleSource(grant.SourceId);
        _workspace.SetSourceRevocationState(grant.SourceId, state == SourceRevocationCommitState.Unknown, true);
        _sourceRevoked(grant.SourceId);
        if (removed) this.RaisePropertyChanged(nameof(Sources));
        if (SelectedSource?.SourceId == grant.SourceId) SelectedSource = null;
        if (state != SourceRevocationCommitState.Unknown) AddPending(grant);
        SetStatus(state == SourceRevocationCommitState.Unknown ? copy => copy.RevocationUnknown : copy => copy.RevocationPending);
    }

    private void AddPending(SourceGrant grant)
    {
        if (!PendingRevocationCleanup.Any(item => item.SourceId == grant.SourceId)) PendingRevocationCleanup.Add(grant with { IsEnabled = false, AccessMode = SourceAccessMode.ReadOnly });
        this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup));
    }

    private void RemovePending(string sourceId)
    {
        var item = PendingRevocationCleanup.FirstOrDefault(value => value.SourceId == sourceId);
        if (item is not null) PendingRevocationCleanup.Remove(item);
        this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup));
    }

    private static Func<WorkspaceCopy, string>? GetReconciliationStatus(SourceReconciliationResult result) => result.Disposition switch
    {
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Incomplete => copy => copy.ScanIncomplete,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Unreachable => copy => copy.ScanUnreachable,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Excluded => copy => copy.ScanExcluded,
        SourceReconciliationDisposition.ScanRejected when result.Status == ScanStatus.Failed => copy => copy.ScanFailed,
        SourceReconciliationDisposition.IndexUnavailable => copy => copy.IndexPending,
        SourceReconciliationDisposition.IndexFailed => copy => copy.IndexUnexpected,
        SourceReconciliationDisposition.GrantUnavailable => copy => copy.ScanFailed,
        _ => null
    };

    private Task RunOperationAsync(Func<CancellationToken, WorkspaceOperationSession, Task> operation, CancellationToken token) =>
        _operations.RunAsync(operation, token,
            (error, session, currentToken) => ReportError(Classify(error), session, currentToken),
            () => { SetStatus(null); OperationError = null; });

    private void ReportError(SourceOperationError error, WorkspaceOperationSession session, CancellationToken token,
        int? expectedEpoch = null, IWorkspaceSession? expectedStore = null)
    {
        void Apply()
        {
            if (!_operations.CanApply(session, token)) return;
            if (expectedEpoch.HasValue && (!_workspace.IsCurrent(expectedStore, expectedEpoch.Value))) return;
            OperationError = error;
            this.RaisePropertyChanged(nameof(Status));
        }
        if (_dispatcher.CheckAccess()) Apply(); else _dispatcher.Post(Apply);
    }

    private void ReportCancellationCallbackFailure()
    {
        var session = _operations.CurrentSession;
        if (session is not null) ReportError(SourceOperationError.Unexpected, session, session.Token);
    }

    private bool CanApplyImport(WorkspaceOperationSession? session, CancellationToken operationToken, CancellationToken captureToken) =>
        _operations.CanApply(session, operationToken) || IsStatusOnlyImport(session, operationToken, captureToken);

    private static bool IsStatusOnlyImport(WorkspaceOperationSession? session, CancellationToken operationToken,
        CancellationToken captureToken) => operationToken.IsCancellationRequested && captureToken.IsCancellationRequested &&
        (session is null || session.UserRequestedCancellation && session.IsActive);

    private bool CanApplyRevocation(WorkspaceOperationSession? session) => session is null || _operations.CanApply(session, session.Token);

    private ImportCapture CaptureImport(CancellationToken operationToken)
    {
        var owner = _workspace.CaptureOwner();
        var linked = CancellationTokenSource.CreateLinkedTokenSource(operationToken, _workspaceImportLifetime.Token);
        return new ImportCapture(owner.Session, owner.WorkspaceEpoch, owner.WorkspaceRoot, linked);
    }

    private void RotateWorkspaceImportLifetime()
    {
        var previous = _workspaceImportLifetime;
        _workspaceImportLifetime = new CancellationTokenSource();
        try { previous.Cancel(); } catch (Exception) { }
        finally { previous.Dispose(); }
    }

    private void SetStatus(Func<WorkspaceCopy, string>? status)
    {
        _statusText = status;
        this.RaisePropertyChanged(nameof(Status));
    }

    private void RaiseLocalizedProperties()
    {
        RaiseAccessModeProperties();
        this.RaisePropertyChanged(nameof(SourcesLabel)); this.RaisePropertyChanged(nameof(ImportLabel));
        this.RaisePropertyChanged(nameof(ImportTextLabel));
        this.RaisePropertyChanged(nameof(SourceTrustNotice));
        this.RaisePropertyChanged(nameof(ReindexLabel)); this.RaisePropertyChanged(nameof(RevokeLabel));
        this.RaisePropertyChanged(nameof(RetryCleanupLabel)); this.RaisePropertyChanged(nameof(CancelLabel));
        this.RaisePropertyChanged(nameof(OperationErrorMessage)); this.RaisePropertyChanged(nameof(Status));
        this.RaisePropertyChanged(nameof(BackgroundIndexStatus));
    }

    private Task OnUiAsync(Action action) => _dispatcher.InvokeAsync(action);
    private Task<T> OnUiAsync<T>(Func<T> action) => _dispatcher.InvokeAsync(action);
    private static SourceOperationError Classify(Exception error) =>
        error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException
            ? SourceOperationError.Expected : SourceOperationError.Unexpected;

    private sealed class ImportCapture(IWorkspaceSession? store, int epoch, string? root, CancellationTokenSource cancellation) : IDisposable
    {
        public IWorkspaceSession? Store { get; } = store;
        public int Epoch { get; } = epoch;
        public string? Root { get; } = root;
        public CancellationToken Token => cancellation.Token;
        public void Dispose() => cancellation.Dispose();
    }
}

/// <summary>Request passed to the window's picker for an explicit source import.</summary>
public sealed record SourcePickerRequest(CancellationToken CancellationToken);

/// <summary>Workspace- and source-bound scan projection handed to the document presentation.</summary>
internal sealed record SourceScanPresentation(MarkdownScanResult Scan, string? SourceId, IWorkspaceSession? Store,
    int WorkspaceEpoch, int? SourceEpoch, WorkspaceOperationSession? OperationSession, CancellationToken OperationToken,
    bool AllowCancelledToken = false);

/// <summary>Completed index revision returned from the stale-hit reconciliation boundary.</summary>
internal sealed record SourceIndexedPresentation(string SourceId, IWorkspaceSession Store, IWorkspaceResources Resources,
    int WorkspaceEpoch, int SourceEpoch);
