using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using Avalonia.Threading;
using Avalonia.Controls;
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

/// <summary>Reactive, testable state for the local workspace explorer.</summary>
public sealed class WorkspaceViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly SearchDocuments _searchDocuments;
    private readonly ImportMarkdownSource _importMarkdownSource;
    private readonly OpenWorkspace _openWorkspace;
    private readonly RevokeSource _revokeSource;
    private readonly OpenSearchHit _openSearchHit;
    private readonly IProgress<string>? _scanProgress;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private UiLanguage _language = UiLanguage.Deutsch;
    private WorkspaceCopy _copy = WorkspaceCopy.For(UiLanguage.Deutsch);
    private MarkdownDocument? _selectedDocument;
    private IWorkspaceSession? _store;
    private string? _workspacePath;
    private string _searchQuery = string.Empty;
    private SourceGrant? _selectedSource;
    private SearchHit? _selectedHit;
    private string _explorerStatus = string.Empty;
    private IWorkspaceResources? _workspaceResources;
    private readonly object _stateGate = new();
    private readonly object _workspaceOpenGate = new();
    private readonly Dictionary<string, int> _sourceEpochs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _excludedSourceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _revokingSourceIds = new(StringComparer.Ordinal);
    private int _workspaceEpoch;
    private int _workspaceOpenAttempt;
    private CancellationTokenSource _workspaceImportLifetime = new();
    private string? _selectedDocumentSourceId;
    private OperationSession? _operationSession;
    private CancellationTokenSource? _activeOperation;
    private bool _isBusy;
    private SourceImportDisposition? _lastImportDisposition;
    private string? _pendingIndexSourceId;
    private ExplorerOperationError? _operationError;

    /// <summary>Describes a safe, presentation-level error category.</summary>
    public enum ExplorerOperationError
    {
        /// <summary>An expected operation failure with a safe localized user message.</summary>
        Expected,
        /// <summary>An unexpected failure reported without exception or document data.</summary>
        Unexpected
    }

    private sealed class OperationSession
    {
        public OperationSession() => Token = Lifetime.Token;

        public CancellationTokenSource Lifetime { get; } = new();
        public CancellationToken Token { get; }
        public bool IsActive { get; set; } = true;
        public int ActiveOperations { get; set; }
        public bool IsDisposed { get; set; }
        public bool IsCancelling { get; set; }
        public bool UserRequestedCancellation { get; set; }
        public List<CancellationTokenSource> DeferredOperationDisposals { get; } = new();
    }

    private sealed class ImportWorkspaceCapture(IWorkspaceSession? store, int epoch, string? root,
        CancellationTokenSource cancellation) : IDisposable
    {
        public IWorkspaceSession? Store { get; } = store;
        public int Epoch { get; } = epoch;
        public string? Root { get; } = root;
        public CancellationToken Token => cancellation.Token;
        public void Dispose() => cancellation.Dispose();
    }

    /// <summary>Request passed from a bound command to the native folder-picker adapter.</summary>
    public sealed record FolderPickerRequest(bool OpenWorkspace, CancellationToken CancellationToken);

    /// <summary>ReactiveUI boundary for the native folder-picker adapter.</summary>
    public Interaction<FolderPickerRequest, Task<string?>> PickFolder { get; } = new();

    /// <summary>Whether an operation lifecycle is active.</summary>
    public bool IsBusy { get => _isBusy; private set => this.RaiseAndSetIfChanged(ref _isBusy, value); }

    /// <summary>Safe presentation error category; no exception details or paths are retained.</summary>
    public ExplorerOperationError? OperationError
    {
        get => _operationError;
        private set
        {
            this.RaiseAndSetIfChanged(ref _operationError, value);
            this.RaisePropertyChanged(nameof(HasOperationError));
            this.RaisePropertyChanged(nameof(HasExplorerStatus));
            this.RaisePropertyChanged(nameof(OperationErrorMessage));
        }
    }

    /// <summary>Whether the latest operation failed and should show its safe localized message.</summary>
    public bool HasOperationError => OperationError.HasValue;

    /// <summary>Whether ordinary explorer status should be shown instead of the operation error.</summary>
    public bool HasExplorerStatus => !HasOperationError;

    /// <summary>Localized, data-free message for the current operation error.</summary>
    public string OperationErrorMessage => HasOperationError ? Copy.ScanFailed : string.Empty;

    /// <summary>Opens the workspace selected through the native picker.</summary>
    public ReactiveCommand<Unit, Unit> OpenWorkspaceCommand { get; }
    /// <summary>Imports the source selected through the native picker.</summary>
    public ReactiveCommand<Unit, Unit> ImportSourceCommand { get; }
    /// <summary>Executes the bounded workspace search.</summary>
    public ReactiveCommand<Unit, Unit> SearchCommand { get; }
    /// <summary>Reconciles the selected source.</summary>
    public ReactiveCommand<Unit, Unit> ReindexCommand { get; }
    /// <summary>Revokes the selected source.</summary>
    public ReactiveCommand<Unit, Unit> RevokeCommand { get; }
    /// <summary>Retries cleanup for a previously revoked source without changing its authorization.</summary>
    public ReactiveCommand<Unit, Unit> RetryRevocationCleanupCommand { get; }
    /// <summary>Opens the selected, revision-checked result.</summary>
    public ReactiveCommand<Unit, Unit> OpenResultCommand { get; }
    /// <summary>Cancels the active command operation.</summary>
    public ReactiveCommand<Unit, Unit> CancelOperationCommand { get; }

    internal Func<IWorkspaceSession, ISourceIndexer>? SourceIndexerOverride { get; set; }
    internal Action? BeforeImportUiCommitOverride { get; set; }
    internal Func<IWorkspaceSession, ISearchIndex>? SearchIndexOverride { get; set; }
    internal Func<WorkspaceOpenPreparation, Task>? WorkspaceOpenPreparedOverride { get; set; }
    internal Action? SearchResultsQueuedOverride { get; set; }
    internal Action? PickerCompletionObservedOverride { get; set; }

    /// <summary>Creates presentation state with its explicit scan, search, and workspace adapter dependencies.</summary>
    /// <param name="searchDocuments">The UI-independent read-only search use case.</param>
    /// <param name="importMarkdownSource">The UI-independent explicit source-import use case.</param>
    /// <param name="openWorkspace">The UI-independent explicit workspace preparation use case.</param>
    /// <param name="revokeSource">The UI-independent, workspace-bound source revocation use case.</param>
    /// <param name="openSearchHit">The UI-independent workspace- and grant-bound hit-opening use case.</param>
    /// <param name="scanProgress">Optional progress sink for explicit scans.</param>
    public WorkspaceViewModel(SearchDocuments searchDocuments,
        ImportMarkdownSource importMarkdownSource,
        OpenWorkspace openWorkspace, RevokeSource revokeSource, OpenSearchHit openSearchHit,
        IProgress<string>? scanProgress = null)
    {
        _searchDocuments = searchDocuments ?? throw new ArgumentNullException(nameof(searchDocuments));
        _importMarkdownSource = importMarkdownSource ?? throw new ArgumentNullException(nameof(importMarkdownSource));
        _openWorkspace = openWorkspace ?? throw new ArgumentNullException(nameof(openWorkspace));
        _revokeSource = revokeSource ?? throw new ArgumentNullException(nameof(revokeSource));
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));
        _scanProgress = scanProgress;
        var idle = this.WhenAnyValue(model => model.IsBusy).Select(busy => !busy);
        var hasSelectedSource = this.WhenAnyValue(model => model.SelectedSource).Select(source => source is not null);
        var hasSelectedHit = this.WhenAnyValue(model => model.SelectedHit).Select(hit => hit is not null);
        OpenWorkspaceCommand = ReactiveCommand.CreateFromTask(token => OpenWorkspaceFromPickerAsync(token), idle);
        ImportSourceCommand = ReactiveCommand.CreateFromTask(token => ImportSourceFromPickerAsync(token), idle);
        SearchCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => SearchCoreAsync(ct, session), token), idle);
        ReindexCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => ReindexCoreAsync(ct, session), token),
            idle.CombineLatest(hasSelectedSource, (canRun, hasSelection) => canRun && hasSelection));
        RevokeCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => RevokeSelectedSourceCoreAsync(ct, session), token),
            idle.CombineLatest(hasSelectedSource, (canRun, hasSelection) => canRun && hasSelection));
        var hasPendingRevocation = this.WhenAnyValue(model => model.HasPendingRevocationCleanup);
        RetryRevocationCleanupCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => RetryRevocationCleanupCoreAsync(ct, session), token),
            idle.CombineLatest(hasPendingRevocation, (canRun, pending) => canRun && pending));
        OpenResultCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync(async (ct, session) => { await OpenSelectedHitCoreAsync(ct, session); }, token),
            idle.CombineLatest(hasSelectedHit, (canRun, hasSelection) => canRun && hasSelection));
        CancelOperationCommand = ReactiveCommand.Create(CancelOperation, this.WhenAnyValue(model => model.IsBusy));
        ToggleLanguage = ReactiveCommand.Create(() =>
        {
            Language = Language == UiLanguage.Deutsch ? UiLanguage.English : UiLanguage.Deutsch;
        });

        this.WhenActivated(disposables =>
        {
            this.WhenAnyValue(viewModel => viewModel.Language)
                .Select(WorkspaceCopy.For)
                .Subscribe(copy => Copy = copy)
                .DisposeWith(disposables);
            foreach (var command in new[] { OpenWorkspaceCommand, ImportSourceCommand, SearchCommand, ReindexCommand, RevokeCommand,
                         RetryRevocationCleanupCommand, OpenResultCommand })
                command.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
        });
    }

    /// <summary>Gets the activation owner for view-bound subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>Starts a new view-owned operation lifetime.</summary>
    public void ActivateOperations()
    {
        VerifyUiThread();
        DeactivateOperations();
        _operationSession = new OperationSession();
        IsBusy = false;
        IWorkspaceResources? resources;
        lock (_stateGate) resources = _workspaceResources;
        resources?.Activate();
    }

    /// <summary>Cancels view-owned work and discards results that complete after deactivation.</summary>
    public void DeactivateOperations()
    {
        VerifyUiThread();
        RotateWorkspaceImportLifetime();
        var session = _operationSession;
        if (session is null) return;
        _operationSession = null;
        session.IsActive = false;
        _activeOperation = null;
        IsBusy = false;
        CancelTokenSource(session, session.Lifetime);
    }

    private async Task RunOperationAsync(Func<CancellationToken, OperationSession, Task> operation, CancellationToken commandToken)
    {
        VerifyUiThread();
        var session = _operationSession;
        if (session is null || !session.IsActive || IsBusy) return;
        var linked = CancellationTokenSource.CreateLinkedTokenSource(session.Lifetime.Token, commandToken);
        session.UserRequestedCancellation = false;
        session.ActiveOperations++;
        _activeOperation = linked;
        IsBusy = true;
        if (OperationError.HasValue) ExplorerStatus = string.Empty;
        OperationError = null;
        try { await operation(linked.Token, session); }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (Exception error) { ReportOperationError(ClassifyOperationError(error), session, linked.Token); }
        finally
        {
            if (session.IsCancelling) session.DeferredOperationDisposals.Add(linked);
            else linked.Dispose();
            if (ReferenceEquals(_activeOperation, linked)) _activeOperation = null;
            session.ActiveOperations--;
            if (ReferenceEquals(_operationSession, session) && session.IsActive) IsBusy = false;
            DisposeSessionWhenIdle(session);
        }
    }

    private Task OpenWorkspaceFromPickerAsync(CancellationToken commandToken) => RunOperationAsync(async (token, session) =>
    {
        var folder = await HandleFolderPickerAsync(true, token, session);
        token.ThrowIfCancellationRequested();
        if (folder is not null) await OpenWorkspaceCoreAsync(folder, token, session);
    }, commandToken);

    private Task ImportSourceFromPickerAsync(CancellationToken commandToken) => RunOperationAsync(async (token, session) =>
    {
        using var capture = await OnUiAsync(() => CaptureImportWorkspace(token));
        try
        {
            var folder = await HandleFolderPickerAsync(false, capture.Token, session);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentCapture(capture.Store, capture.Epoch)) return;
            if (folder is not null) await ImportFolderCoreAsync(folder, token, session, capture);
        }
        catch (Exception error)
        {
            if (error is OperationCanceledException && capture.Token.IsCancellationRequested)
            {
                if (token.IsCancellationRequested && session.UserRequestedCancellation &&
                    IsCurrentCapture(capture.Store, capture.Epoch))
                    await RecordImportOutcomeForOperationAsync(ScanStatus.Cancelled, null, session, token,
                        capture.Epoch, capture.Store);
                return;
            }
            if (IsCurrentCapture(capture.Store, capture.Epoch))
            {
                await RecordImportOutcomeForOperationAsync(ScanStatus.Failed, "picker-or-adapter-error", session, token,
                    capture.Epoch, capture.Store);
                ReportOperationError(ClassifyOperationError(error), session, token, capture.Epoch, capture.Store);
            }
        }
    }, commandToken);

    private async Task<string?> HandleFolderPickerAsync(bool openWorkspace, CancellationToken token, OperationSession session)
    {
        var pending = await PickFolder.Handle(new FolderPickerRequest(openWorkspace, token));
        try
        {
            return await pending.WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            try { await pending.WaitAsync(session.Token); }
            catch (OperationCanceledException) when (session.Token.IsCancellationRequested)
            {
                _ = ObservePickerCompletionAsync(pending);
            }
            catch (Exception) { /* Awaiting the completed picker observes its failure; cancellation owns the result. */ }
            throw;
        }
    }

    private async Task ObservePickerCompletionAsync(Task<string?> pending)
    {
        try { await pending.ConfigureAwait(false); }
        catch (Exception) { /* Observe late adapter failures without retaining their data. */ }
        finally { PickerCompletionObservedOverride?.Invoke(); }
    }

    private void CancelOperation()
    {
        var session = _operationSession;
        var activeOperation = _activeOperation;
        if (session is null || activeOperation is null) return;
        void CancelCapturedOperation()
        {
            if (session.IsActive && ReferenceEquals(_operationSession, session) &&
                ReferenceEquals(_activeOperation, activeOperation))
            {
                session.UserRequestedCancellation = true;
                CancelTokenSource(session, activeOperation);
            }
        }
        if (Dispatcher.UIThread.CheckAccess()) CancelCapturedOperation();
        else Dispatcher.UIThread.Post(CancelCapturedOperation);
    }

    private void ReportUnexpectedCommandError()
    {
        var session = _operationSession;
        if (session is null) return;
        var token = session.Token;
        void Report()
        {
            ReportOperationError(ExplorerOperationError.Unexpected, session, token);
        }
        if (Dispatcher.UIThread.CheckAccess()) Report();
        else Dispatcher.UIThread.Post(Report);
    }

    private void ReportOperationError(ExplorerOperationError error, OperationSession session, CancellationToken token,
        int? expectedEpoch = null, IWorkspaceSession? expectedStore = null)
    {
        void Apply()
        {
            if (!CanApplyOperationResult(session, token)) return;
            if (expectedEpoch.HasValue && (expectedEpoch.Value != Volatile.Read(ref _workspaceEpoch) ||
                (expectedStore is not null && !ReferenceEquals(CaptureWorkspace().Store, expectedStore)))) return;
            OperationError = error;
            ExplorerStatus = Copy.ScanFailed;
        }
        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    private static void VerifyUiThread()
    {
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("Operation lifecycle changes must be serialized on the UI thread.");
    }

    private void DisposeSessionWhenIdle(OperationSession session)
    {
        if (!session.IsActive && session.ActiveOperations == 0 && !session.IsCancelling && !session.IsDisposed)
        {
            session.IsDisposed = true;
            session.Lifetime.Dispose();
        }
    }

    private void CancelTokenSource(OperationSession session, CancellationTokenSource source)
    {
        var wasCancelling = session.IsCancelling;
        var cancellationCallbackFailed = false;
        session.IsCancelling = true;
        try { source.Cancel(); }
        catch (Exception) { cancellationCallbackFailed = true; }
        finally
        {
            session.IsCancelling = wasCancelling;
            if (!wasCancelling)
            {
                foreach (var deferred in session.DeferredOperationDisposals)
                {
                    try { deferred.Dispose(); }
                    catch (Exception) { /* A broken cancellation callback must not skip remaining cleanup. */ }
                }
                session.DeferredOperationDisposals.Clear();
                DisposeSessionWhenIdle(session);
            }
        }
        if (cancellationCallbackFailed && session.IsActive && ReferenceEquals(_operationSession, session))
            ReportOperationError(ExplorerOperationError.Unexpected, session, session.Token);
    }

    private bool CanApplyOperationResult(OperationSession? session, CancellationToken token) =>
        !token.IsCancellationRequested &&
        (session is null || (session.IsActive && ReferenceEquals(_operationSession, session)));

    private bool CanApplyImportResult(OperationSession? session, CancellationToken operationToken,
        CancellationToken workspaceBoundToken, out bool statusOnly)
    {
        statusOnly = false;
        if (!workspaceBoundToken.IsCancellationRequested)
            return CanApplyOperationResult(session, operationToken);
        if (!operationToken.IsCancellationRequested) return false;
        if (session is null)
        {
            statusOnly = true;
            return true;
        }
        if (!session.IsActive || !session.UserRequestedCancellation || !ReferenceEquals(_operationSession, session)) return false;
        statusOnly = true;
        return true;
    }

    private async Task RecordImportOutcomeForOperationAsync(ScanStatus status, string? errorCode,
        OperationSession session, CancellationToken token, int? expectedEpoch = null, IWorkspaceSession? expectedStore = null)
    {
        await ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode),
            epoch: expectedEpoch ?? Volatile.Read(ref _workspaceEpoch), expectedStore: expectedStore,
            operationSession: session, cancellationToken: token,
            allowCancelledToken: status == ScanStatus.Cancelled);
    }

    private static ExplorerOperationError ClassifyOperationError(Exception error) =>
        error is WorkspaceOpenRejectedException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException
            ? ExplorerOperationError.Expected
            : ExplorerOperationError.Unexpected;

    /// <summary>Gets the command that switches between German and English.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLanguage { get; }

    /// <summary>Gets the latest scan, scoped to the explicitly selected workspace source.</summary>
    public MarkdownScanResult? Scan
    {
        get => _scan;
        private set => SetScanResult(value, selectFirstCompleteDocument: true);
    }

    private void SetScanResult(MarkdownScanResult? value, bool selectFirstCompleteDocument)
    {
        this.RaiseAndSetIfChanged(ref _scan, value, nameof(Scan));
        this.RaisePropertyChanged(nameof(ScanSummary));
        if (selectFirstCompleteDocument && value?.Status == ScanStatus.Complete)
            SelectedDocument = value.Documents.FirstOrDefault();
    }

    /// <summary>Document selected from the last complete scan.</summary>
    public MarkdownDocument? SelectedDocument
    {
        get => _selectedDocument;
        set { this.RaiseAndSetIfChanged(ref _selectedDocument, value); this.RaisePropertyChanged(nameof(MarkdownPreview)); }
    }

    /// <summary>Native Avalonia controls built from a safe Markdown AST; never HTML.</summary>
    public Control? MarkdownPreview => SelectedDocument is null ? null : SafeMarkdownView.Create(SelectedDocument.Content);

    /// <summary>Gets the latest complete result; failed or cancelled attempts never replace it.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;

    /// <summary>Explicitly opened local workspace root. It contains only the opaque identity marker and the two stores.</summary>
    public string? WorkspacePath { get => _workspacePath; private set => this.RaiseAndSetIfChanged(ref _workspacePath, value); }
    /// <summary>Safe local display name of the open workspace.</summary>
    public string WorkspaceHeader => WorkspacePath is null ? Copy.EmptyTitle : Path.GetFileName(WorkspacePath);
    /// <summary>Whether an explicit local workspace is open.</summary>
    public bool IsWorkspaceOpen => _store is not null;
    /// <summary>Enabled source grants in the current workspace.</summary>
    public ObservableCollection<SourceGrant> Sources { get; } = new();
    /// <summary>Disabled grants whose derived index cleanup can be resumed safely.</summary>
    public ObservableCollection<SourceGrant> PendingRevocationCleanup { get; } = new();
    /// <summary>Whether the current workspace has idempotent cleanup work to retry.</summary>
    public bool HasPendingRevocationCleanup => PendingRevocationCleanup.Count != 0;
    /// <summary>Current bounded full-text search results.</summary>
    public ObservableCollection<SearchHit> SearchHits { get; } = new();
    /// <summary>Selected granted source.</summary>
    public SourceGrant? SelectedSource { get => _selectedSource; set => this.RaiseAndSetIfChanged(ref _selectedSource, value); }
    /// <summary>Selected search result.</summary>
    public SearchHit? SelectedHit { get => _selectedHit; set => this.RaiseAndSetIfChanged(ref _selectedHit, value); }
    /// <summary>Search expression, limited by the store to eight literal terms.</summary>
    public string SearchQuery { get => _searchQuery; set => this.RaiseAndSetIfChanged(ref _searchQuery, value); }
    /// <summary>Localized-neutral status for workspace and search operations.</summary>
    public string ExplorerStatus { get => _explorerStatus; private set => this.RaiseAndSetIfChanged(ref _explorerStatus, value); }
    /// <summary>Stops watcher and periodic reconciliation jobs when the explorer window closes.</summary>
    public void DisposeSourceWatchers()
    {
        IWorkspaceResources? resources;
        lock (_stateGate) resources = _workspaceResources;
        resources?.StopWatchers();
    }

    /// <summary>Stops all reconciliation tasks asynchronously without blocking a window transition.</summary>
    public async Task DisposeSourceWatchersAsync()
    {
        var resources = await OnUiAsync(() =>
        {
            lock (_stateGate) return _workspaceResources;
        });
        if (resources is not null) await resources.StopWatchersAsync().ConfigureAwait(false);
    }

    /// <summary>Opens only the folder explicitly selected by the user; a random ID is kept in a local marker for reopening.</summary>
    public Task OpenWorkspaceAsync(string root, CancellationToken cancellationToken = default) =>
        OpenWorkspaceCoreAsync(root, cancellationToken, operationSession: null);

    private async Task OpenWorkspaceCoreAsync(string root, CancellationToken cancellationToken, OperationSession? operationSession)
    {
        int openAttempt;
        lock (_workspaceOpenGate) openAttempt = ++_workspaceOpenAttempt;
        await using var preparation = await _openWorkspace.PrepareAsync(root, cancellationToken).ConfigureAwait(false);
        if (WorkspaceOpenPreparedOverride is { } preparedHook)
            await preparedHook(preparation).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentWorkspaceOpenAttempt(openAttempt) || !CanApplyOperationResult(operationSession, cancellationToken)) return;

        IWorkspaceResources? superseded = null;
        var committed = false;
        try
        {
            await OnUiAsync(() =>
            {
                lock (_workspaceOpenGate)
                {
                    if (openAttempt != _workspaceOpenAttempt || !CanApplyOperationResult(operationSession, cancellationToken)) return;
                    var preparedResources = preparation.TransferResources();
                    RotateWorkspaceImportLifetime();
                    Interlocked.Increment(ref _workspaceEpoch);
                    lock (_stateGate)
                    {
                        superseded = _workspaceResources;
                        _workspaceResources = preparedResources;
                        _store = preparedResources.Session;
                        _excludedSourceIds.Clear();
                        _revokingSourceIds.Clear();
                        foreach (var sourceId in preparation.ExcludedSourceIds) _excludedSourceIds.Add(sourceId);
                        _sourceEpochs.Clear();
                    }
                    committed = true;
                    WorkspacePath = preparation.Root;
                    Sources.Clear(); SearchHits.Clear(); PendingRevocationCleanup.Clear();
                    foreach (var cleanupCandidate in preparation.RevocationCleanupCandidates) PendingRevocationCleanup.Add(cleanupCandidate);
                    this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup));
                    Scan = null; SelectedDocument = null; _selectedDocumentSourceId = null;
                    _lastImportDisposition = null; _pendingIndexSourceId = null;
                    SelectedHit = null; SelectedSource = null;
                    _lastCompleteScan = null; this.RaisePropertyChanged(nameof(LastCompleteScan));
                    foreach (var grant in preparation.VisibleSources) Sources.Add(grant);
                    this.RaisePropertyChanged(nameof(IsWorkspaceOpen));
                    this.RaisePropertyChanged(nameof(WorkspaceHeader));
                    ExplorerStatus = preparation.RevocationCleanupStateUnknown && preparation.RevocationCleanupCandidates.Count > 0
                        ? Copy.RevocationIndexUnknown
                        : Copy.WorkspaceLabel + ": " + Path.GetFileName(preparation.Root);
                    preparedResources.Activate();
                }
            });
        }
        finally
        {
            if (committed && superseded is not null) await superseded.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Indexes a source only after explicit picker selection and a complete bounded scan.</summary>
    public Task ImportFolderAsync(string folder, CancellationToken cancellationToken = default) =>
        ImportFolderCoreAsync(folder, cancellationToken, operationSession: null);

    private async Task ImportFolderCoreAsync(string folder, CancellationToken cancellationToken, OperationSession? operationSession,
        ImportWorkspaceCapture? workspaceCapture = null)
    {
        var captured = workspaceCapture ?? await OnUiAsync(() => CaptureImportWorkspace(cancellationToken));
        var ownsCapture = workspaceCapture is null;
        var store = captured.Store;
        var epoch = captured.Epoch;
        var workspaceRoot = captured.Root;
        try
        {
            var result = await _importMarkdownSource.ExecuteAsync(store?.Id, store is null ? null : workspaceRoot, folder,
                store, store is null ? null : SourceIndexerOverride?.Invoke(store) ?? store,
                captured.Token, _scanProgress).ConfigureAwait(false);
            if (!CanApplyImportResult(operationSession, cancellationToken, captured.Token, out _) ||
                !IsCurrentCapture(store, epoch)) return;

            var root = Path.GetFullPath(folder);
            await OnUiAsync(() =>
            {
                BeforeImportUiCommitOverride?.Invoke();
                if (!CanApplyImportResult(operationSession, cancellationToken, captured.Token, out var statusOnly) ||
                    !IsCurrentCapture(store, epoch)) return;

                if (result.SourceId is not null && store is not null)
                {
                    var grant = new SourceGrant(result.SourceId, root, IsEnabled: true);
                    if (!Sources.Any(source => source.SourceId == grant.SourceId)) Sources.Add(grant);
                    lock (_stateGate)
                    {
                        _workspaceResources?.TryAddReconciler(grant);
                    }
                }

                _lastImportDisposition = result.Disposition;
                _pendingIndexSourceId = result.Disposition is SourceImportDisposition.GrantCommittedIndexPending or
                    SourceImportDisposition.GrantCommittedIndexUnexpectedFailure ? result.SourceId : null;
                if (result.Disposition is SourceImportDisposition.GrantCommittedIndexPending or
                    SourceImportDisposition.GrantCommittedIndexUnexpectedFailure)
                {
                    ExplorerStatus = result.Disposition == SourceImportDisposition.GrantCommittedIndexPending
                        ? Copy.IndexPending : Copy.IndexUnexpected;
                    this.RaisePropertyChanged(nameof(ScanSummary));
                    return;
                }

                if (statusOnly)
                {
                    if (result.SourceId is not null && result.ScanStatus == ScanStatus.Complete)
                    {
                        ExplorerStatus = Copy.ImportIndexedNoPreview;
                    }
                    else
                    {
                        _lastImportDisposition = null;
                        _pendingIndexSourceId = null;
                        var status = result.ScanStatus == ScanStatus.Complete ? ScanStatus.Cancelled : result.ScanStatus;
                        Scan = new MarkdownScanResult(status, Array.Empty<MarkdownDocument>());
                        ExplorerStatus = string.Empty;
                    }
                    this.RaisePropertyChanged(nameof(ScanSummary));
                    return;
                }

                var scan = new MarkdownScanResult(result.ScanStatus, result.Documents,
                    result.Disposition == SourceImportDisposition.OverlapRejected ? "workspace-source-overlap" : null,
                    result.ScanStatus == ScanStatus.Complete ? root : null);
                Scan = scan;
                if (scan.Status == ScanStatus.Complete)
                {
                    _selectedDocumentSourceId = result.SourceId;
                    _lastCompleteScan = scan;
                    this.RaisePropertyChanged(nameof(LastCompleteScan));
                }
                ExplorerStatus = string.Empty;
                this.RaisePropertyChanged(nameof(ScanSummary));
            });
        }
        finally
        {
            if (ownsCapture) captured.Dispose();
        }
    }

    /// <summary>Searches only this workspace, with scope fixed to its opaque identity.</summary>
    public Task SearchAsync(CancellationToken cancellationToken = default) =>
        SearchCoreAsync(cancellationToken, operationSession: null);

    private async Task SearchCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var (store, epoch) = CaptureWorkspace();
        if (store is null) { await OnUiAsync(() => { if (CanApplyOperationResult(operationSession, cancellationToken)) ExplorerStatus = Copy.WorkspaceClosed; }); return; }
        var query = await OnUiAsync(() => SearchQuery);
        var visibleSourceIds = await OnUiAsync(() => Sources.Select(source => source.SourceId).ToArray());
        if (!IsCurrent(store, epoch)) return;
        HashSet<string> excluded;
        Dictionary<string, int> sourceEpochs;
        lock (_stateGate)
        {
            excluded = new HashSet<string>(_excludedSourceIds, StringComparer.Ordinal);
            if (_workspaceResources is { } resources)
                excluded.UnionWith(resources.UnavailableSourceIds);
            excluded.UnionWith(_revokingSourceIds);
            sourceEpochs = visibleSourceIds.Where(sourceId => !excluded.Contains(sourceId))
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(sourceId => sourceId, sourceId => _sourceEpochs.GetValueOrDefault(sourceId), StringComparer.Ordinal);
        }
        var allowedIds = sourceEpochs.Keys.ToArray();
        var limit = 20;
        var searchIndex = SearchIndexOverride?.Invoke(store) ?? store;
        SearchOutcome outcome;
        try
        {
            outcome = await _searchDocuments.ExecuteAsync(searchIndex, store.Id, query, limit, allowedIds, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
        catch
        {
            await OnUiAsync(() =>
            {
                if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
                OperationError = ExplorerOperationError.Unexpected;
                ExplorerStatus = Copy.ScanFailed;
            });
            return;
        }
        if (outcome is SearchCancelled) return;
        if (outcome is SearchFailed)
        {
            await OnUiAsync(() =>
            {
                if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
                OperationError = ExplorerOperationError.Expected;
                ExplorerStatus = Copy.ScanFailed;
            });
            return;
        }
        var hits = ((SearchSucceeded)outcome).Hits;
        if (!IsCurrent(store, epoch)) return;
        var safeHits = hits.Where(hit => sourceEpochs.ContainsKey(hit.SourceId)).Take(limit).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var applyResults = OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_stateGate)
                safeHits = safeHits.Where(hit => sourceEpochs.TryGetValue(hit.SourceId, out var captured) &&
                    _sourceEpochs.GetValueOrDefault(hit.SourceId) == captured && !IsSourceExcludedLocked(hit.SourceId) &&
                    !_revokingSourceIds.Contains(hit.SourceId)).ToArray();
            SearchHits.Clear(); foreach (var hit in safeHits) SearchHits.Add(hit);
            if (SelectedHit is not null && !safeHits.Contains(SelectedHit)) SelectedHit = null;
            ExplorerStatus = string.Format(Copy.SearchResults, safeHits.Length);
        });
        SearchResultsQueuedOverride?.Invoke();
        await applyResults;
    }

    /// <summary>Reconciles the selected source through the same bounded full scan as watcher hints.</summary>
    public Task ReindexAsync(CancellationToken cancellationToken = default) =>
        ReindexCoreAsync(cancellationToken, operationSession: null);

    private async Task ReindexCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var capture = await OnUiAsync(() =>
        {
            lock (_stateGate)
                return (Grant: SelectedSource, Store: _store, Owner: _workspaceResources,
                    Epoch: Volatile.Read(ref _workspaceEpoch), SourceEpoch: SelectedSource is null ? 0 : _sourceEpochs.GetValueOrDefault(SelectedSource.SourceId));
        });
        var grant = capture.Grant;
        var store = capture.Store;
        var owner = capture.Owner;
        var epoch = capture.Epoch;
        var sourceEpoch = capture.SourceEpoch;
        if (grant is null || store is null || owner is null || !ReferenceEquals(owner.Session, store)) return;
        ISourceReconciler? reconciler;
        lock (_stateGate) reconciler = ReferenceEquals(_workspaceResources, owner) ? owner.GetReconciler(grant.SourceId) : null;
        if (reconciler is null)
        {
            await SetReconciliationStatusAsync(copy => copy.ScanUnreachable, store, epoch, grant.SourceId, sourceEpoch,
                owner, grant.Root, allowUnavailableSelectedSource: true, requireSelectedSource: true,
                expectedHit: null, operationSession, cancellationToken);
            return;
        }
        var result = await reconciler.ReconcileAsync(grant, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
        if (result.Disposition == SourceReconciliationDisposition.Indexed && result.Scan is { } completeScan)
        {
            var currentGrant = (await store.GetSourceGrantsAsync(store.Id, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(item => item.IsEnabled && item.SourceId == grant.SourceId);
            if (!IsCurrent(store, epoch) || currentGrant is null || !SourcePathRules.SamePath(currentGrant.Root, grant.Root)) return;
            cancellationToken.ThrowIfCancellationRequested();
            await ApplyScanResultAsync(completeScan, grant.SourceId, epoch, store, sourceEpoch,
                operationSession, cancellationToken);
            return;
        }

        var status = GetReconciliationStatus(result);
        if (status is not null)
            await SetReconciliationStatusAsync(status, store, epoch, grant.SourceId, sourceEpoch,
                owner, grant.Root, allowUnavailableSelectedSource: false, requireSelectedSource: true,
                expectedHit: null, operationSession, cancellationToken);
    }

    private async Task SetReconciliationStatusAsync(Func<WorkspaceCopy, string> getStatus, IWorkspaceSession store, int epoch,
        string sourceId, int sourceEpoch, IWorkspaceResources owner, string root, bool allowUnavailableSelectedSource,
        bool requireSelectedSource, SearchHit? expectedHit, OperationSession? operationSession, CancellationToken cancellationToken)
    {
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_stateGate)
            {
                if (!ReferenceEquals(_workspaceResources, owner) || !ReferenceEquals(owner.Session, store) ||
                    _sourceEpochs.GetValueOrDefault(sourceId) != sourceEpoch || _excludedSourceIds.Contains(sourceId) ||
                    _revokingSourceIds.Contains(sourceId)) return;
                if (requireSelectedSource)
                {
                    if (SelectedSource is not { } selected || selected.SourceId != sourceId ||
                        !SourcePathRules.SamePath(selected.Root, root)) return;
                }
                else if (expectedHit is null || !Equals(SelectedHit, expectedHit)) return;
                var unavailable = owner.UnavailableSourceIds.Contains(sourceId);
                if (unavailable && !allowUnavailableSelectedSource) return;
                if (allowUnavailableSelectedSource && !unavailable) return;
            }
            ExplorerStatus = getStatus(Copy);
        });
    }

    private static Func<WorkspaceCopy, string>? GetReconciliationStatus(SourceReconciliationResult result) =>
        result.Disposition switch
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

    /// <summary>Hides the source authoritatively before removing it from the UI and retryable index cleanup.</summary>
    public Task RevokeSelectedSourceAsync(CancellationToken cancellationToken = default) =>
        RevokeSelectedSourceCoreAsync(cancellationToken, operationSession: null);

    private async Task RevokeSelectedSourceCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var grant = await OnUiAsync(() => SelectedSource);
        if (grant is null) return;
        var (store, owner, epoch) = CaptureWorkspaceResources();
        if (store is null || owner is null) return;
        lock (_stateGate)
        {
            _revokingSourceIds.Add(grant.SourceId);
            _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
        }
        await ExecuteRevocationAsync(grant, store, owner, epoch, operationSession, cancellationToken).ConfigureAwait(false);
    }

    private async Task RetryRevocationCleanupCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var (store, owner, epoch) = CaptureWorkspaceResources();
        if (store is null || owner is null) return;
        var grants = await OnUiAsync(() => PendingRevocationCleanup.ToArray());
        if (grants.Length == 0) return;
        var unexpected = false;
        foreach (var grant in grants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrent(store, epoch)) return;
            lock (_stateGate)
            {
                _revokingSourceIds.Add(grant.SourceId);
                _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
            }
            var result = await ExecuteRevocationAsync(grant, store, owner, epoch, operationSession, cancellationToken).ConfigureAwait(false);
            unexpected |= result.FailureKind == SourceRevocationFailureKind.Unexpected || result.PresentationBoundaryFailed ||
                          result.CleanupState == SourceRevocationCleanupState.QuiescenceUnconfirmed;
        }
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyRevocationPresentation(operationSession)) return;
            if (PendingRevocationCleanup.Count > 0)
                ExplorerStatus = unexpected ? Copy.RevocationUnexpected : Copy.RevocationPending;
        });
    }

    private async Task<SourceRevocationResult> ExecuteRevocationAsync(SourceGrant grant, IWorkspaceSession store, IWorkspaceResources owner,
        int epoch, OperationSession? operationSession, CancellationToken cancellationToken)
    {
        var result = await _revokeSource.ExecuteAsync(store, owner, grant, state => OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyRevocationPresentation(operationSession)) return;
            HideRevokedSource(grant, state);
        }), cancellationToken).ConfigureAwait(false);

        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyRevocationPresentation(operationSession)) return;
            var commitKnownOrUncertain = result.CommitState is SourceRevocationCommitState.Confirmed or
                SourceRevocationCommitState.AlreadyDisabled or SourceRevocationCommitState.Unknown;
            if (commitKnownOrUncertain || result.CleanupState == SourceRevocationCleanupState.SkippedAfterReauthorization)
            {
                if (commitKnownOrUncertain && (result.PresentationBoundaryFailed ||
                    !PendingRevocationCleanup.Any(item => item.SourceId == grant.SourceId)))
                    HideRevokedSource(grant, result.CommitState);
                switch (result.CleanupState)
                {
                    case SourceRevocationCleanupState.Completed:
                    case SourceRevocationCleanupState.SkippedAfterReauthorization:
                        RemovePendingRevocation(grant.SourceId);
                        ExplorerStatus = result.CleanupState == SourceRevocationCleanupState.SkippedAfterReauthorization
                            ? Copy.RevocationReauthorized
                            : result.FailureKind == SourceRevocationFailureKind.Unexpected || result.PresentationBoundaryFailed
                                ? Copy.RevocationUnexpectedComplete
                                : Copy.RevocationComplete;
                        lock (_stateGate) _revokingSourceIds.Remove(grant.SourceId);
                        break;
                    case SourceRevocationCleanupState.Pending:
                    case SourceRevocationCleanupState.QuiescenceUnconfirmed:
                        SetPendingRevocation(grant);
                        ExplorerStatus = result.FailureKind == SourceRevocationFailureKind.Unexpected || result.PresentationBoundaryFailed ||
                                         result.CleanupState == SourceRevocationCleanupState.QuiescenceUnconfirmed
                            ? Copy.RevocationUnexpected
                            : Copy.RevocationPending;
                        break;
                    default:
                        ExplorerStatus = Copy.RevocationUnknown;
                        lock (_stateGate) _revokingSourceIds.Add(grant.SourceId);
                        break;
                }
                return;
            }

            lock (_stateGate)
            {
                _revokingSourceIds.Remove(grant.SourceId);
                _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
            }
            ExplorerStatus = result.FailureKind switch
            {
                SourceRevocationFailureKind.ExpectedPersistence => Copy.RevocationFailed,
                SourceRevocationFailureKind.Cancelled => Copy.RevocationCancelled,
                SourceRevocationFailureKind.Unexpected => Copy.RevocationUnexpected,
                _ when !result.ScopeMatched => Copy.RevocationFailed,
                _ => Copy.RevocationFailed
            };
        });
        return result;
    }

    private void HideRevokedSource(SourceGrant grant, SourceRevocationCommitState state)
    {
        Sources.Remove(Sources.FirstOrDefault(item => item.SourceId == grant.SourceId) ?? grant);
        for (var i = SearchHits.Count - 1; i >= 0; i--)
            if (SearchHits[i].SourceId == grant.SourceId) SearchHits.RemoveAt(i);
        if (SelectedHit?.SourceId == grant.SourceId) SelectedHit = null;
        if (SelectedSource?.SourceId == grant.SourceId) SelectedSource = null;
        if (_selectedDocumentSourceId == grant.SourceId)
        {
            Scan = null;
            SelectedDocument = null;
            _selectedDocumentSourceId = null;
            _lastCompleteScan = null;
            this.RaisePropertyChanged(nameof(LastCompleteScan));
        }
        lock (_stateGate)
        {
            if (state == SourceRevocationCommitState.Unknown) _revokingSourceIds.Add(grant.SourceId);
            else _revokingSourceIds.Remove(grant.SourceId);
            _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
        }
        if (state != SourceRevocationCommitState.Unknown) SetPendingRevocation(grant);
        ExplorerStatus = state == SourceRevocationCommitState.Unknown ? Copy.RevocationUnknown : Copy.RevocationPending;
    }

    private void SetPendingRevocation(SourceGrant grant)
    {
        if (PendingRevocationCleanup.All(item => item.SourceId != grant.SourceId)) PendingRevocationCleanup.Add(grant with { IsEnabled = false });
        this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup));
    }

    private void RemovePendingRevocation(string sourceId)
    {
        var existing = PendingRevocationCleanup.FirstOrDefault(item => item.SourceId == sourceId);
        if (existing is not null) PendingRevocationCleanup.Remove(existing);
        this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup));
    }

    private bool CanApplyRevocationPresentation(OperationSession? operationSession) =>
        operationSession is null || (operationSession.IsActive && ReferenceEquals(_operationSession, operationSession));

    /// <summary>Opens a hit only if current source permission and file revision still match the indexed revision.</summary>
    public Task<bool> OpenSelectedHitAsync(CancellationToken cancellationToken = default) =>
        OpenSelectedHitCoreAsync(cancellationToken, operationSession: null);

    private async Task<bool> OpenSelectedHitCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var capture = await OnUiAsync(() =>
        {
            lock (_stateGate)
            {
                var hit = SelectedHit;
                var scope = Sources.Where(grant => grant.IsEnabled && !_revokingSourceIds.Contains(grant.SourceId) &&
                    !IsSourceExcludedLocked(grant.SourceId)).ToArray();
                return (Store: _store, Owner: _workspaceResources, Epoch: Volatile.Read(ref _workspaceEpoch),
                    Hit: hit, SourceEpoch: hit is null ? 0 : _sourceEpochs.GetValueOrDefault(hit.SourceId),
                    AuthorizedScope: scope);
            }
        });
        var store = capture.Store;
        var owner = capture.Owner;
        var hit = capture.Hit;
        var epoch = capture.Epoch;
        var sourceEpoch = capture.SourceEpoch;
        if (store is null || owner is null || hit is null || !ReferenceEquals(owner.Session, store) ||
            !CanApplyOperationResult(operationSession, cancellationToken)) return false;

        var result = await _openSearchHit.ExecuteAsync(store, store.Id, hit, capture.AuthorizedScope, cancellationToken)
            .ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested || !IsCurrent(store, epoch) ||
            !CanApplyOperationResult(operationSession, cancellationToken)) return false;

        switch (result.Disposition)
        {
            case OpenSearchHitDisposition.Opened when result.Grant is { } grant && result.Scan is { } scan && result.Document is { } document:
                return await CommitOpenedHitAsync(hit, grant, scan, document, store, owner, epoch, sourceEpoch,
                    operationSession, cancellationToken);
            case OpenSearchHitDisposition.Stale when result.Grant is { } staleGrant:
                return await ReconcileStaleHitAsync(hit, staleGrant, store, owner, epoch, sourceEpoch,
                    operationSession, cancellationToken);
            case OpenSearchHitDisposition.Unavailable when result.ScanStatus is { } status && status != ScanStatus.Cancelled:
                Func<WorkspaceCopy, string> message = status switch
                {
                    ScanStatus.Incomplete => copy => copy.ScanIncomplete,
                    ScanStatus.Unreachable => copy => copy.ScanUnreachable,
                    ScanStatus.Excluded => copy => copy.ScanExcluded,
                    _ => copy => copy.ScanFailed
                };
                await SetReconciliationStatusAsync(message, store, epoch, hit.SourceId, sourceEpoch, owner,
                    result.Grant?.Root ?? string.Empty, allowUnavailableSelectedSource: false,
                    requireSelectedSource: false, expectedHit: hit, operationSession, cancellationToken);
                return false;
            case OpenSearchHitDisposition.ExpectedFailure:
                await SetOpenHitErrorAsync(ExplorerOperationError.Expected, hit, store, owner, epoch, sourceEpoch,
                    operationSession, cancellationToken);
                return false;
            case OpenSearchHitDisposition.UnexpectedFailure:
                await SetOpenHitErrorAsync(ExplorerOperationError.Unexpected, hit, store, owner, epoch, sourceEpoch,
                    operationSession, cancellationToken);
                return false;
            default:
                return false;
        }
    }

    private async Task<bool> CommitOpenedHitAsync(SearchHit hit, SourceGrant grant, MarkdownScanResult scan,
        MarkdownDocument document, IWorkspaceSession store, IWorkspaceResources owner, int epoch, int sourceEpoch,
        OperationSession? operationSession, CancellationToken cancellationToken)
    {
        var opened = false;
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_stateGate)
            {
                if (!ReferenceEquals(_workspaceResources, owner) || !ReferenceEquals(owner.Session, store) ||
                    _sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || IsSourceExcludedLocked(hit.SourceId) ||
                    _revokingSourceIds.Contains(hit.SourceId) || !Equals(SelectedHit, hit) ||
                    !Sources.Any(source => source.IsEnabled && source.SourceId == hit.SourceId &&
                        SourcePathRules.SamePath(source.Root, grant.Root))) return;
            }
            if (cancellationToken.IsCancellationRequested) return;
            SetScanResult(scan, selectFirstCompleteDocument: false);
            _selectedDocumentSourceId = hit.SourceId;
            _lastCompleteScan = scan;
            this.RaisePropertyChanged(nameof(LastCompleteScan));
            SelectedDocument = document;
            opened = true;
        });
        return opened;
    }

    private async Task<bool> ReconcileStaleHitAsync(SearchHit hit, SourceGrant grant, IWorkspaceSession store,
        IWorkspaceResources owner, int epoch, int sourceEpoch, OperationSession? operationSession,
        CancellationToken cancellationToken)
    {
        ISourceReconciler? reconciler;
        lock (_stateGate)
        {
            if (!ReferenceEquals(_workspaceResources, owner) || !ReferenceEquals(owner.Session, store) ||
                _sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || IsSourceExcludedLocked(hit.SourceId) ||
                _revokingSourceIds.Contains(hit.SourceId) || !Equals(SelectedHit, hit)) return false;
            reconciler = owner.GetReconciler(grant.SourceId);
        }
        if (reconciler is null) return false;

        var result = await reconciler.ReconcileAsync(grant, cancellationToken).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested || !IsCurrent(store, epoch) ||
            !CanApplyOperationResult(operationSession, cancellationToken)) return false;
        if (result.Disposition != SourceReconciliationDisposition.Indexed || result.Scan is null)
        {
            var status = GetReconciliationStatus(result);
            if (status is not null)
                await SetReconciliationStatusAsync(status, store, epoch, hit.SourceId, sourceEpoch, owner,
                    grant.Root, allowUnavailableSelectedSource: false, requireSelectedSource: false,
                    expectedHit: hit, operationSession, cancellationToken);
            return false;
        }

        var currentGrant = (await store.GetSourceGrantsAsync(store.Id, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(item => item.IsEnabled && item.SourceId == grant.SourceId);
        if (cancellationToken.IsCancellationRequested || !IsCurrent(store, epoch) || currentGrant is null ||
            !SourcePathRules.SamePath(currentGrant.Root, grant.Root) ||
            !CanApplyOperationResult(operationSession, cancellationToken)) return false;

        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_stateGate)
                if (!ReferenceEquals(_workspaceResources, owner) || _sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch ||
                    IsSourceExcludedLocked(hit.SourceId) || _revokingSourceIds.Contains(hit.SourceId) ||
                    !Equals(SelectedHit, hit) || !Sources.Any(source => source.IsEnabled && source.SourceId == hit.SourceId &&
                        SourcePathRules.SamePath(source.Root, grant.Root))) return;
            if (hit.SourceId == _pendingIndexSourceId)
            {
                _pendingIndexSourceId = null;
                _lastImportDisposition = null;
                this.RaisePropertyChanged(nameof(ScanSummary));
            }
            ExplorerStatus = Copy.IndexRefreshed;
        });
        return false;
    }

    private async Task SetOpenHitErrorAsync(ExplorerOperationError error, SearchHit hit, IWorkspaceSession store,
        IWorkspaceResources owner, int epoch, int sourceEpoch, OperationSession? operationSession,
        CancellationToken cancellationToken)
    {
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_stateGate)
                if (!ReferenceEquals(_workspaceResources, owner) || _sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch ||
                    IsSourceExcludedLocked(hit.SourceId) || _revokingSourceIds.Contains(hit.SourceId) ||
                    !Equals(SelectedHit, hit)) return;
            OperationError = error;
            ExplorerStatus = Copy.ScanFailed;
        });
    }

    /// <summary>Gets a localized summary without exposing local paths.</summary>
    public string ScanSummary => _lastImportDisposition switch
    {
        SourceImportDisposition.GrantCommittedIndexPending => Copy.IndexPending,
        SourceImportDisposition.GrantCommittedIndexUnexpectedFailure => Copy.IndexUnexpected,
        _ when Scan is null => string.Empty,
        _ => Scan.Status switch
        {
            ScanStatus.Complete => string.Format(Copy.ScanComplete, Scan.Documents.Count),
            ScanStatus.Incomplete => Copy.ScanIncomplete,
            ScanStatus.Unreachable => Copy.ScanUnreachable,
            ScanStatus.Excluded => Copy.ScanExcluded,
            ScanStatus.Cancelled => Copy.ScanCancelled,
            _ => Copy.ScanFailed
        }
    };

    /// <summary>Shows a safe UI outcome for a picker failure, cancellation, or invalid URI.</summary>
    public async Task RecordImportOutcomeAsync(ScanStatus status, string? errorCode = null) =>
        await ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode), epoch: Volatile.Read(ref _workspaceEpoch));

    private async Task ApplyScanResultAsync(MarkdownScanResult result, string? sourceId = null, int? epoch = null,
        IWorkspaceSession? expectedStore = null, int? expectedSourceEpoch = null, OperationSession? operationSession = null,
        CancellationToken cancellationToken = default, bool allowCancelledToken = false)
    {
        void Apply()
        {
            if (!(allowCancelledToken
                    ? operationSession is null || (operationSession.IsActive && ReferenceEquals(_operationSession, operationSession))
                    : CanApplyOperationResult(operationSession, cancellationToken))) return;
            if (epoch.HasValue && (epoch.Value != Volatile.Read(ref _workspaceEpoch) ||
                (expectedStore is not null && !ReferenceEquals(CaptureWorkspace().Store, expectedStore)))) return;
            if (sourceId is not null && expectedSourceEpoch.HasValue)
            {
                lock (_stateGate)
                    if (_sourceEpochs.GetValueOrDefault(sourceId) != expectedSourceEpoch.Value ||
                        IsSourceExcludedLocked(sourceId) || _revokingSourceIds.Contains(sourceId)) return;
            }
            Scan = result;
            if (result.Status == ScanStatus.Complete)
            {
                _selectedDocumentSourceId = sourceId;
                _lastCompleteScan = result;
                this.RaisePropertyChanged(nameof(LastCompleteScan));
                if (sourceId is not null && sourceId == _pendingIndexSourceId)
                {
                    _pendingIndexSourceId = null;
                    _lastImportDisposition = null;
                    this.RaisePropertyChanged(nameof(ScanSummary));
                }
            }
        }

        await OnUiAsync(Apply);
    }

    private Task OnUiAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) { action(); return Task.CompletedTask; }
        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    private Task<T> OnUiAsync<T>(Func<T> action)
    {
        if (Dispatcher.UIThread.CheckAccess()) return Task.FromResult(action());
        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    private (IWorkspaceSession? Store, int Epoch) CaptureWorkspace()
    {
        lock (_stateGate) return (_store, Volatile.Read(ref _workspaceEpoch));
    }

    private (IWorkspaceSession? Store, IWorkspaceResources? Owner, int Epoch) CaptureWorkspaceResources()
    {
        lock (_stateGate) return (_store, _workspaceResources, Volatile.Read(ref _workspaceEpoch));
    }

    private ImportWorkspaceCapture CaptureImportWorkspace(CancellationToken operationToken)
    {
        var captured = CaptureWorkspace();
        var linkedLifetime = CancellationTokenSource.CreateLinkedTokenSource(operationToken, _workspaceImportLifetime.Token);
        return new ImportWorkspaceCapture(captured.Store, captured.Epoch, WorkspacePath, linkedLifetime);
    }

    private void RotateWorkspaceImportLifetime()
    {
        var previous = _workspaceImportLifetime;
        _workspaceImportLifetime = new CancellationTokenSource();
        try { previous.Cancel(); }
        catch (Exception) { /* ImportMarkdownSource checks cancellation at each awaited boundary. */ }
        finally { previous.Dispose(); }
    }

    private bool IsCurrent(IWorkspaceSession store, int epoch)
    {
        lock (_stateGate) return epoch == Volatile.Read(ref _workspaceEpoch) && ReferenceEquals(_store, store);
    }

    private bool IsSourceExcludedLocked(string sourceId) => _excludedSourceIds.Contains(sourceId) ||
        _workspaceResources?.UnavailableSourceIds.Contains(sourceId) == true;

    private bool IsCurrentCapture(IWorkspaceSession? store, int epoch)
    {
        lock (_stateGate) return epoch == Volatile.Read(ref _workspaceEpoch) && ReferenceEquals(_store, store);
    }

    private bool IsCurrentWorkspaceOpenAttempt(int attempt)
    {
        lock (_workspaceOpenGate) return attempt == _workspaceOpenAttempt;
    }

    /// <summary>Gets or sets the selected interface language.</summary>
    public UiLanguage Language
    {
        get => _language;
        set => this.RaiseAndSetIfChanged(ref _language, value);
    }

    /// <summary>Gets the labels currently displayed by the shell.</summary>
    public WorkspaceCopy Copy
    {
        get => _copy;
        private set
        {
            this.RaiseAndSetIfChanged(ref _copy, value);
            this.RaisePropertyChanged(nameof(ScanSummary));
            this.RaisePropertyChanged(nameof(WorkspaceHeader));
            this.RaisePropertyChanged(nameof(OperationErrorMessage));
        }
    }
}
