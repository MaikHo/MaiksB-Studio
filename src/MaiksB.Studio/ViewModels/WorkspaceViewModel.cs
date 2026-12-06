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

/// <summary>Reactive, testable state for the local workspace explorer.</summary>
public sealed class WorkspaceViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly ImportMarkdownSource _importMarkdownSource;
    private readonly OpenWorkspace _openWorkspace;
    private readonly RevokeSource _revokeSource;
    private readonly OpenSearchHit _openSearchHit;
    private readonly IProgress<string>? _scanProgress;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly WorkspacePresentationContext _presentation;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly SearchViewModel _search;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private UiLanguage _language = UiLanguage.Deutsch;
    private WorkspaceCopy _copy = WorkspaceCopy.For(UiLanguage.Deutsch);
    private MarkdownDocument? _selectedDocument;
    private string? _workspacePath;
    private SourceGrant? _selectedSource;
    private string _explorerStatus = string.Empty;
    private readonly object _workspaceOpenGate = new();
    private int _workspaceOpenAttempt;
    private CancellationTokenSource _workspaceImportLifetime = new();
    private string? _selectedDocumentSourceId;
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

    /// <summary>The single window operation lifecycle shared with the search module.</summary>
    public WorkspaceOperationLifecycle Operations => _operations;

    /// <summary>The specialized workspace search presentation.</summary>
    public SearchViewModel Search => _search;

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
    /// <summary>Reconciles the selected source.</summary>
    public ReactiveCommand<Unit, Unit> ReindexCommand { get; }
    /// <summary>Revokes the selected source.</summary>
    public ReactiveCommand<Unit, Unit> RevokeCommand { get; }
    /// <summary>Retries cleanup for a previously revoked source without changing its authorization.</summary>
    public ReactiveCommand<Unit, Unit> RetryRevocationCleanupCommand { get; }
    /// <summary>Opens the selected, revision-checked result.</summary>
    public ReactiveCommand<SearchHit, Unit> OpenResultCommand { get; }

    /// <summary>Creates presentation state with its explicit scan, search, and workspace adapter dependencies.</summary>
    /// <param name="search">The specialized search presentation composed for this window.</param>
    /// <param name="presentation">The shared window-bound workspace owner and scope projection.</param>
    /// <param name="operations">The single shared window operation lifecycle.</param>
    /// <param name="importMarkdownSource">The UI-independent explicit source-import use case.</param>
    /// <param name="openWorkspace">The UI-independent explicit workspace preparation use case.</param>
    /// <param name="revokeSource">The UI-independent, workspace-bound source revocation use case.</param>
    /// <param name="openSearchHit">The UI-independent workspace- and grant-bound hit-opening use case.</param>
    /// <param name="uiDispatcher">The presentation-thread handoff.</param>
    /// <param name="scanProgress">Optional progress sink for explicit scans.</param>
    internal WorkspaceViewModel(SearchViewModel search, WorkspacePresentationContext presentation,
        WorkspaceOperationLifecycle operations,
        ImportMarkdownSource importMarkdownSource,
        OpenWorkspace openWorkspace, RevokeSource revokeSource, OpenSearchHit openSearchHit,
        IUiDispatcher uiDispatcher, IProgress<string>? scanProgress = null)
    {
        _search = search ?? throw new ArgumentNullException(nameof(search));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _importMarkdownSource = importMarkdownSource ?? throw new ArgumentNullException(nameof(importMarkdownSource));
        _openWorkspace = openWorkspace ?? throw new ArgumentNullException(nameof(openWorkspace));
        _revokeSource = revokeSource ?? throw new ArgumentNullException(nameof(revokeSource));
        _openSearchHit = openSearchHit ?? throw new ArgumentNullException(nameof(openSearchHit));
        _scanProgress = scanProgress;
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _operations.CancellationCallbackFailed += ReportUnexpectedCommandError;
        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        var hasSelectedSource = this.WhenAnyValue(model => model.SelectedSource).Select(source => source is not null);
        OpenWorkspaceCommand = ReactiveCommand.CreateFromTask(token => OpenWorkspaceFromPickerAsync(token), idle);
        ImportSourceCommand = ReactiveCommand.CreateFromTask(token => ImportSourceFromPickerAsync(token), idle);
        ReindexCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => ReindexCoreAsync(ct, session), token),
            idle.CombineLatest(hasSelectedSource, (canRun, hasSelection) => canRun && hasSelection));
        RevokeCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => RevokeSelectedSourceCoreAsync(ct, session), token),
            idle.CombineLatest(hasSelectedSource, (canRun, hasSelection) => canRun && hasSelection));
        var hasPendingRevocation = this.WhenAnyValue(model => model.HasPendingRevocationCleanup);
        RetryRevocationCleanupCommand = ReactiveCommand.CreateFromTask(token => RunOperationAsync((ct, session) => RetryRevocationCleanupCoreAsync(ct, session), token),
            idle.CombineLatest(hasPendingRevocation, (canRun, pending) => canRun && pending));
        var hasSelectedHit = _search.WhenAnyValue(model => model.SelectedHit).Select(hit => hit is not null);
        OpenResultCommand = ReactiveCommand.CreateFromTask<SearchHit>(
            (hit, token) => RunOperationAsync((ct, session) => OpenSelectedHitCoreAsync(hit, ct, session), token),
            idle.CombineLatest(hasSelectedHit, (canRun, hasSelection) => canRun && hasSelection));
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
            OpenWorkspaceCommand.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
            ImportSourceCommand.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
            ReindexCommand.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
            RevokeCommand.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
            RetryRevocationCleanupCommand.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
            OpenResultCommand.ThrownExceptions.Subscribe(_ => ReportUnexpectedCommandError()).DisposeWith(disposables);
        });
    }

    /// <summary>Gets the activation owner for view-bound subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>Starts a new view-owned operation lifetime.</summary>
    public void ActivateOperations()
    {
        VerifyUiThread();
        DeactivateOperations();
        _operations.Activate();
        IWorkspaceResources? resources;
        lock (_presentation.Gate) resources = _presentation.Resources;
        resources?.Activate();
    }

    /// <summary>Cancels view-owned work and discards results that complete after deactivation.</summary>
    public void DeactivateOperations()
    {
        VerifyUiThread();
        RotateWorkspaceImportLifetime();
        _operations.Deactivate();
    }

    private Task RunOperationAsync(Func<CancellationToken, WorkspaceOperationSession, Task> operation, CancellationToken commandToken)
    {
        if (OperationError.HasValue) ExplorerStatus = string.Empty;
        OperationError = null;
        return _operations.RunAsync(operation, commandToken,
            (error, session, token) => ReportOperationError(ClassifyOperationError(error), session, token));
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

    private async Task<string?> HandleFolderPickerAsync(bool openWorkspace, CancellationToken token, WorkspaceOperationSession session)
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
                ObservePickerCompletion(pending);
            }
            catch (Exception) { /* Awaiting the completed picker observes its failure; cancellation owns the result. */ }
            throw;
        }
    }

    private static void ObservePickerCompletion(Task<string?> pending)
    {
        _ = pending.ContinueWith(completed => _ = completed.Exception, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void ReportUnexpectedCommandError()
    {
        var session = _operations.CurrentSession;
        if (session is null) return;
        var token = session.Token;
        void Report()
        {
            ReportOperationError(ExplorerOperationError.Unexpected, session, token);
        }
        if (_uiDispatcher.CheckAccess()) Report();
        else _uiDispatcher.Post(Report);
    }

    private void ReportOperationError(ExplorerOperationError error, WorkspaceOperationSession session, CancellationToken token,
        int? expectedEpoch = null, IWorkspaceSession? expectedStore = null)
    {
        void Apply()
        {
            if (!CanApplyOperationResult(session, token)) return;
            if (expectedEpoch.HasValue && (expectedEpoch.Value != Volatile.Read(ref _presentation.WorkspaceEpoch) ||
                (expectedStore is not null && !ReferenceEquals(CaptureWorkspace().Store, expectedStore)))) return;
            OperationError = error;
            ExplorerStatus = Copy.ScanFailed;
        }
        if (_uiDispatcher.CheckAccess()) Apply();
        else _uiDispatcher.Post(Apply);
    }

    private void VerifyUiThread()
    {
        if (!_uiDispatcher.CheckAccess())
            throw new InvalidOperationException("Operation lifecycle changes must be serialized on the UI thread.");
    }

    private bool CanApplyOperationResult(WorkspaceOperationSession? session, CancellationToken token) =>
        _operations.CanApply(session, token);

    private bool CanApplyImportResult(WorkspaceOperationSession? session, CancellationToken operationToken,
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
        if (!_operations.CanApply(session, session.Token) || !session.UserRequestedCancellation) return false;
        statusOnly = true;
        return true;
    }

    private async Task RecordImportOutcomeForOperationAsync(ScanStatus status, string? errorCode,
        WorkspaceOperationSession session, CancellationToken token, int? expectedEpoch = null, IWorkspaceSession? expectedStore = null)
    {
        await ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode),
            epoch: expectedEpoch ?? Volatile.Read(ref _presentation.WorkspaceEpoch), expectedStore: expectedStore,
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
        set => this.RaiseAndSetIfChanged(ref _selectedDocument, value);
    }

    /// <summary>Gets the latest complete result; failed or cancelled attempts never replace it.</summary>
    public MarkdownScanResult? LastCompleteScan => _lastCompleteScan;

    /// <summary>Explicitly opened local workspace root. It contains only the opaque identity marker and the two stores.</summary>
    public string? WorkspacePath { get => _workspacePath; private set => this.RaiseAndSetIfChanged(ref _workspacePath, value); }
    /// <summary>Safe local display name of the open workspace.</summary>
    public string WorkspaceHeader => WorkspacePath is null ? Copy.EmptyTitle : Path.GetFileName(WorkspacePath);
    /// <summary>Whether an explicit local workspace is open.</summary>
    public bool IsWorkspaceOpen => _presentation.Session is not null;
    /// <summary>Enabled source grants in the current workspace.</summary>
    public ObservableCollection<SourceGrant> Sources => _presentation.Sources;
    /// <summary>Disabled grants whose derived index cleanup can be resumed safely.</summary>
    public ObservableCollection<SourceGrant> PendingRevocationCleanup { get; } = new();
    /// <summary>Whether the current workspace has idempotent cleanup work to retry.</summary>
    public bool HasPendingRevocationCleanup => PendingRevocationCleanup.Count != 0;
    /// <summary>Current bounded full-text search results.</summary>
        /// <summary>Selected granted source.</summary>
    public SourceGrant? SelectedSource { get => _selectedSource; set => this.RaiseAndSetIfChanged(ref _selectedSource, value); }
    /// <summary>Localized-neutral status for workspace and search operations.</summary>
    public string ExplorerStatus { get => _explorerStatus; private set => this.RaiseAndSetIfChanged(ref _explorerStatus, value); }
    /// <summary>Stops watcher and periodic reconciliation jobs when the explorer window closes.</summary>
    public void DisposeSourceWatchers()
    {
        IWorkspaceResources? resources;
        lock (_presentation.Gate) resources = _presentation.Resources;
        resources?.StopWatchers();
    }

    /// <summary>Stops all reconciliation tasks asynchronously without blocking a window transition.</summary>
    public async Task DisposeSourceWatchersAsync()
    {
        var resources = await OnUiAsync(() =>
        {
            lock (_presentation.Gate) return _presentation.Resources;
        });
        if (resources is not null) await resources.StopWatchersAsync().ConfigureAwait(false);
    }

    /// <summary>Opens only the folder explicitly selected by the user; a random ID is kept in a local marker for reopening.</summary>
    public Task OpenWorkspaceAsync(string root, CancellationToken cancellationToken = default) =>
        OpenWorkspaceCoreAsync(root, cancellationToken, operationSession: null);

    private async Task OpenWorkspaceCoreAsync(string root, CancellationToken cancellationToken, WorkspaceOperationSession? operationSession)
    {
        int openAttempt;
        lock (_workspaceOpenGate) openAttempt = ++_workspaceOpenAttempt;
        await using var preparation = await _openWorkspace.PrepareAsync(root, cancellationToken).ConfigureAwait(false);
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
                    Interlocked.Increment(ref _presentation.WorkspaceEpoch);
                    lock (_presentation.Gate)
                    {
                        superseded = _presentation.Resources;
                        _presentation.Resources = preparedResources;
                        _presentation.Session = preparedResources.Session;
                        _presentation.ExcludedSourceIds.Clear();
                        _presentation.RevokingSourceIds.Clear();
                        foreach (var sourceId in preparation.ExcludedSourceIds) _presentation.ExcludedSourceIds.Add(sourceId);
                        _presentation.SourceEpochs.Clear();
                    }
                    committed = true;
                    WorkspacePath = preparation.Root;
                    Sources.Clear(); PendingRevocationCleanup.Clear();
                    foreach (var cleanupCandidate in preparation.RevocationCleanupCandidates) PendingRevocationCleanup.Add(cleanupCandidate);
                    this.RaisePropertyChanged(nameof(HasPendingRevocationCleanup));
                    Scan = null; SelectedDocument = null; _selectedDocumentSourceId = null;
                    _lastImportDisposition = null; _pendingIndexSourceId = null;
                    _search.ClearForWorkspaceChange(); SelectedSource = null;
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

    private async Task ImportFolderCoreAsync(string folder, CancellationToken cancellationToken, WorkspaceOperationSession? operationSession,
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
                store, store,
                captured.Token, _scanProgress).ConfigureAwait(false);
            if (!CanApplyImportResult(operationSession, cancellationToken, captured.Token, out _) ||
                !IsCurrentCapture(store, epoch)) return;

            var root = Path.GetFullPath(folder);
            await OnUiAsync(() =>
            {
                if (!CanApplyImportResult(operationSession, cancellationToken, captured.Token, out var statusOnly) ||
                    !IsCurrentCapture(store, epoch)) return;

                if (result.SourceId is not null && store is not null)
                {
                    var grant = new SourceGrant(result.SourceId, root, IsEnabled: true);
                    if (!Sources.Any(source => source.SourceId == grant.SourceId)) Sources.Add(grant);
                    lock (_presentation.Gate)
                    {
                        _presentation.Resources?.TryAddReconciler(grant);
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

    /// <summary>Reconciles the selected source through the same bounded full scan as watcher hints.</summary>
    public Task ReindexAsync(CancellationToken cancellationToken = default) =>
        ReindexCoreAsync(cancellationToken, operationSession: null);

    private async Task ReindexCoreAsync(CancellationToken cancellationToken, WorkspaceOperationSession? operationSession)
    {
        var capture = await OnUiAsync(() =>
        {
            lock (_presentation.Gate)
                return (Grant: SelectedSource, Store: _presentation.Session, Owner: _presentation.Resources,
                    Epoch: Volatile.Read(ref _presentation.WorkspaceEpoch), SourceEpoch: SelectedSource is null ? 0 : _presentation.SourceEpochs.GetValueOrDefault(SelectedSource.SourceId));
        });
        var grant = capture.Grant;
        var store = capture.Store;
        var owner = capture.Owner;
        var epoch = capture.Epoch;
        var sourceEpoch = capture.SourceEpoch;
        if (grant is null || store is null || owner is null || !ReferenceEquals(owner.Session, store)) return;
        ISourceReconciler? reconciler;
        lock (_presentation.Gate) reconciler = ReferenceEquals(_presentation.Resources, owner) ? owner.GetReconciler(grant.SourceId) : null;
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
            if (!IsCurrent(store, epoch)) return;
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
        bool requireSelectedSource, SearchHit? expectedHit, WorkspaceOperationSession? operationSession, CancellationToken cancellationToken)
    {
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_presentation.Gate)
            {
                if (!ReferenceEquals(_presentation.Resources, owner) || !ReferenceEquals(owner.Session, store) ||
                    _presentation.SourceEpochs.GetValueOrDefault(sourceId) != sourceEpoch || _presentation.ExcludedSourceIds.Contains(sourceId) ||
                    _presentation.RevokingSourceIds.Contains(sourceId)) return;
                if (requireSelectedSource)
                {
                    if (SelectedSource is not { } selected || selected.SourceId != sourceId ||
                        !SourcePathRules.SamePath(selected.Root, root)) return;
                }
                else if (expectedHit is null || !_search.IsSelected(expectedHit)) return;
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

    private async Task RevokeSelectedSourceCoreAsync(CancellationToken cancellationToken, WorkspaceOperationSession? operationSession)
    {
        var grant = await OnUiAsync(() => SelectedSource);
        if (grant is null) return;
        var (store, owner, epoch) = CaptureWorkspaceResources();
        if (store is null || owner is null) return;
        lock (_presentation.Gate)
        {
            _presentation.RevokingSourceIds.Add(grant.SourceId);
            _presentation.SourceEpochs[grant.SourceId] = _presentation.SourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
        }
        await ExecuteRevocationAsync(grant, store, owner, epoch, operationSession, cancellationToken).ConfigureAwait(false);
    }

    private async Task RetryRevocationCleanupCoreAsync(CancellationToken cancellationToken, WorkspaceOperationSession? operationSession)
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
            lock (_presentation.Gate)
            {
                _presentation.RevokingSourceIds.Add(grant.SourceId);
                _presentation.SourceEpochs[grant.SourceId] = _presentation.SourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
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
        int epoch, WorkspaceOperationSession? operationSession, CancellationToken cancellationToken)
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
                        lock (_presentation.Gate) _presentation.RevokingSourceIds.Remove(grant.SourceId);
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
                        lock (_presentation.Gate) _presentation.RevokingSourceIds.Add(grant.SourceId);
                        break;
                }
                return;
            }

            lock (_presentation.Gate)
            {
                _presentation.RevokingSourceIds.Remove(grant.SourceId);
                _presentation.SourceEpochs[grant.SourceId] = _presentation.SourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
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
        _search.RemoveSource(grant.SourceId);
        if (SelectedSource?.SourceId == grant.SourceId) SelectedSource = null;
        if (_selectedDocumentSourceId == grant.SourceId)
        {
            Scan = null;
            SelectedDocument = null;
            _selectedDocumentSourceId = null;
            _lastCompleteScan = null;
            this.RaisePropertyChanged(nameof(LastCompleteScan));
        }
        lock (_presentation.Gate)
        {
            if (state == SourceRevocationCommitState.Unknown) _presentation.RevokingSourceIds.Add(grant.SourceId);
            else _presentation.RevokingSourceIds.Remove(grant.SourceId);
            _presentation.SourceEpochs[grant.SourceId] = _presentation.SourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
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

    private bool CanApplyRevocationPresentation(WorkspaceOperationSession? operationSession) =>
        operationSession is null || _operations.CanApply(operationSession, operationSession.Token);

    /// <summary>Opens a hit only if current source permission and file revision still match the indexed revision.</summary>
    public Task<bool> OpenSelectedHitAsync(SearchHit hit, CancellationToken cancellationToken = default) =>
        OpenSelectedHitCoreAsync(hit, cancellationToken, operationSession: null);

    private async Task<bool> OpenSelectedHitCoreAsync(SearchHit requestedHit, CancellationToken cancellationToken, WorkspaceOperationSession? operationSession)
    {
        var capture = await OnUiAsync(() =>
        {
            lock (_presentation.Gate)
            {
                var hit = requestedHit;
                var scope = Sources.Where(grant => grant.IsEnabled && !_presentation.RevokingSourceIds.Contains(grant.SourceId) &&
                    !IsSourceExcludedLocked(grant.SourceId)).ToArray();
                return (Store: _presentation.Session, Owner: _presentation.Resources, Epoch: Volatile.Read(ref _presentation.WorkspaceEpoch),
                    Hit: hit, SourceEpoch: hit is null ? 0 : _presentation.SourceEpochs.GetValueOrDefault(hit.SourceId),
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
        WorkspaceOperationSession? operationSession, CancellationToken cancellationToken)
    {
        var opened = false;
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_presentation.Gate)
            {
                if (!ReferenceEquals(_presentation.Resources, owner) || !ReferenceEquals(owner.Session, store) ||
                    _presentation.SourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || IsSourceExcludedLocked(hit.SourceId) ||
                    _presentation.RevokingSourceIds.Contains(hit.SourceId) || !_search.IsSelected(hit) ||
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
        IWorkspaceResources owner, int epoch, int sourceEpoch, WorkspaceOperationSession? operationSession,
        CancellationToken cancellationToken)
    {
        ISourceReconciler? reconciler;
        lock (_presentation.Gate)
        {
            if (!ReferenceEquals(_presentation.Resources, owner) || !ReferenceEquals(owner.Session, store) ||
                _presentation.SourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || IsSourceExcludedLocked(hit.SourceId) ||
                _presentation.RevokingSourceIds.Contains(hit.SourceId) || !_search.IsSelected(hit)) return false;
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

        if (cancellationToken.IsCancellationRequested || !IsCurrent(store, epoch) ||
            !CanApplyOperationResult(operationSession, cancellationToken)) return false;

        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_presentation.Gate)
                if (!ReferenceEquals(_presentation.Resources, owner) || _presentation.SourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch ||
                    IsSourceExcludedLocked(hit.SourceId) || _presentation.RevokingSourceIds.Contains(hit.SourceId) ||
                    !_search.IsSelected(hit) || !Sources.Any(source => source.IsEnabled && source.SourceId == hit.SourceId &&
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
        IWorkspaceResources owner, int epoch, int sourceEpoch, WorkspaceOperationSession? operationSession,
        CancellationToken cancellationToken)
    {
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            lock (_presentation.Gate)
                if (!ReferenceEquals(_presentation.Resources, owner) || _presentation.SourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch ||
                    IsSourceExcludedLocked(hit.SourceId) || _presentation.RevokingSourceIds.Contains(hit.SourceId) ||
                    !_search.IsSelected(hit)) return;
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
        await ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode), epoch: Volatile.Read(ref _presentation.WorkspaceEpoch));

    private async Task ApplyScanResultAsync(MarkdownScanResult result, string? sourceId = null, int? epoch = null,
        IWorkspaceSession? expectedStore = null, int? expectedSourceEpoch = null, WorkspaceOperationSession? operationSession = null,
        CancellationToken cancellationToken = default, bool allowCancelledToken = false)
    {
        void Apply()
        {
            if (!(allowCancelledToken
                    ? operationSession is null || _operations.CanApply(operationSession, operationSession.Token)
                    : CanApplyOperationResult(operationSession, cancellationToken))) return;
            if (epoch.HasValue && (epoch.Value != Volatile.Read(ref _presentation.WorkspaceEpoch) ||
                (expectedStore is not null && !ReferenceEquals(CaptureWorkspace().Store, expectedStore)))) return;
            if (sourceId is not null && expectedSourceEpoch.HasValue)
            {
                lock (_presentation.Gate)
                    if (_presentation.SourceEpochs.GetValueOrDefault(sourceId) != expectedSourceEpoch.Value ||
                        IsSourceExcludedLocked(sourceId) || _presentation.RevokingSourceIds.Contains(sourceId)) return;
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
        return _uiDispatcher.InvokeAsync(action);
    }

    private Task<T> OnUiAsync<T>(Func<T> action)
    {
        return _uiDispatcher.InvokeAsync(action);
    }

    private (IWorkspaceSession? Store, int Epoch) CaptureWorkspace()
    {
        lock (_presentation.Gate) return (_presentation.Session, Volatile.Read(ref _presentation.WorkspaceEpoch));
    }

    private (IWorkspaceSession? Store, IWorkspaceResources? Owner, int Epoch) CaptureWorkspaceResources()
    {
        lock (_presentation.Gate) return (_presentation.Session, _presentation.Resources, Volatile.Read(ref _presentation.WorkspaceEpoch));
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
        lock (_presentation.Gate) return epoch == Volatile.Read(ref _presentation.WorkspaceEpoch) && ReferenceEquals(_presentation.Session, store);
    }

    private bool IsSourceExcludedLocked(string sourceId) => _presentation.ExcludedSourceIds.Contains(sourceId) ||
        _presentation.Resources?.UnavailableSourceIds.Contains(sourceId) == true;

    private bool IsCurrentCapture(IWorkspaceSession? store, int epoch)
    {
        lock (_presentation.Gate) return epoch == Volatile.Read(ref _presentation.WorkspaceEpoch) && ReferenceEquals(_presentation.Session, store);
    }

    private bool IsCurrentWorkspaceOpenAttempt(int attempt)
    {
        lock (_workspaceOpenGate) return attempt == _workspaceOpenAttempt;
    }

    /// <summary>Gets or sets the selected interface language.</summary>
    public UiLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            this.RaiseAndSetIfChanged(ref _language, value);
            _presentation.Language = value;
        }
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
