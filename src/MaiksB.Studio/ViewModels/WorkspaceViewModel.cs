using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using Avalonia.Threading;
using Avalonia.Controls;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.Core.Search;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;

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
/// <param name="CancelImport">The active folder-picker cancel action.</param>
/// <param name="OpenWorkspace">The explicit workspace folder action.</param>
/// <param name="Search">The local full-text search action.</param>
/// <param name="SearchPlaceholder">The bounded query hint.</param>
/// <param name="Reindex">The selected-source reconciliation action.</param>
/// <param name="Revoke">The selected-source revocation action.</param>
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
    string CancelImport,
    string OpenWorkspace,
    string Search,
    string SearchPlaceholder,
    string Reindex,
    string Revoke,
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
            WorkspaceResources.GetString(nameof(CancelImport), culture),
            WorkspaceResources.GetString(nameof(OpenWorkspace), culture),
            WorkspaceResources.GetString(nameof(Search), culture),
            WorkspaceResources.GetString(nameof(SearchPlaceholder), culture),
            WorkspaceResources.GetString(nameof(Reindex), culture),
            WorkspaceResources.GetString(nameof(Revoke), culture),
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
    private readonly MarkdownSourceScanner _scanner;
    private readonly SearchDocuments _searchDocuments;
    private readonly IWorkspaceStoreFactory _storeFactory;
    private readonly IProgress<string>? _scanProgress;
    private MarkdownScanResult? _scan;
    private MarkdownScanResult? _lastCompleteScan;
    private UiLanguage _language = UiLanguage.Deutsch;
    private WorkspaceCopy _copy = WorkspaceCopy.For(UiLanguage.Deutsch);
    private MarkdownDocument? _selectedDocument;
    private WorkspaceStore? _store;
    private string? _workspacePath;
    private string _searchQuery = string.Empty;
    private WorkspaceStore.SourceGrant? _selectedSource;
    private SearchHit? _selectedHit;
    private string _explorerStatus = string.Empty;
    private readonly Dictionary<string, MarkdownSourceReconciler> _reconcilers = new(StringComparer.Ordinal);
    private readonly object _stateGate = new();
    private readonly object _workspaceOpenGate = new();
    private readonly Dictionary<string, int> _sourceEpochs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _excludedSourceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _revokingSourceIds = new(StringComparer.Ordinal);
    private int _workspaceEpoch;
    private int _workspaceOpenAttempt;
    private string? _selectedDocumentSourceId;
    private OperationSession? _operationSession;
    private CancellationTokenSource? _activeOperation;
    private bool _isBusy;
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
        public List<CancellationTokenSource> DeferredOperationDisposals { get; } = new();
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
    /// <summary>Opens the selected, revision-checked result.</summary>
    public ReactiveCommand<Unit, Unit> OpenResultCommand { get; }
    /// <summary>Cancels the active command operation.</summary>
    public ReactiveCommand<Unit, Unit> CancelOperationCommand { get; }

    internal Func<WorkspaceStore, string, CancellationToken, Task>? RevokedSourceCleanupOverride { get; set; }
    internal Func<WorkspaceStore, ISearchIndex>? SearchIndexOverride { get; set; }
    internal Func<CancellationToken, Task>? OpenHitBeforeCommitOverride { get; set; }
    internal Func<IReadOnlyCollection<MarkdownSourceReconciler>, Task>? WorkspaceOpenPreparedOverride { get; set; }
    internal Action? SearchResultsQueuedOverride { get; set; }
    internal Action? PickerCompletionObservedOverride { get; set; }

    /// <summary>Creates presentation state with its explicit scan, search, and workspace adapter dependencies.</summary>
    /// <param name="scanner">The bounded read-only Markdown scanner.</param>
    /// <param name="searchDocuments">The UI-independent read-only search use case.</param>
    /// <param name="storeFactory">The Infrastructure adapter factory for explicit workspaces.</param>
    /// <param name="scanProgress">Optional progress sink for explicit scans.</param>
    public WorkspaceViewModel(MarkdownSourceScanner scanner, SearchDocuments searchDocuments,
        IWorkspaceStoreFactory storeFactory, IProgress<string>? scanProgress = null)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _searchDocuments = searchDocuments ?? throw new ArgumentNullException(nameof(searchDocuments));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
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
            foreach (var command in new[] { OpenWorkspaceCommand, ImportSourceCommand, SearchCommand, ReindexCommand, RevokeCommand, OpenResultCommand })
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
    }

    /// <summary>Cancels view-owned work and discards results that complete after deactivation.</summary>
    public void DeactivateOperations()
    {
        VerifyUiThread();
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
        try
        {
            var folder = await HandleFolderPickerAsync(false, token, session);
            token.ThrowIfCancellationRequested();
            if (folder is not null) await ImportFolderCoreAsync(folder, token, session);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await RecordImportOutcomeForOperationAsync(ScanStatus.Cancelled, "cancelled", session, token);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            await RecordImportOutcomeForOperationAsync(ScanStatus.Cancelled, "cancelled", session, token);
        }
        catch (Exception error)
        {
            await RecordImportOutcomeForOperationAsync(ScanStatus.Failed, "picker-or-adapter-error", session, token);
            ReportOperationError(ClassifyOperationError(error), session, token);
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
                CancelTokenSource(session, activeOperation);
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

    private void ReportOperationError(ExplorerOperationError error, OperationSession session, CancellationToken token)
    {
        void Apply()
        {
            if (!CanApplyOperationResult(session, token)) return;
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

    private async Task RecordImportOutcomeForOperationAsync(ScanStatus status, string errorCode,
        OperationSession session, CancellationToken token)
    {
        await ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode),
            epoch: Volatile.Read(ref _workspaceEpoch), operationSession: session, cancellationToken: token,
            allowCancelledToken: status == ScanStatus.Cancelled);
    }

    private static ExplorerOperationError ClassifyOperationError(Exception error) =>
        error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException
            ? ExplorerOperationError.Expected
            : ExplorerOperationError.Unexpected;

    /// <summary>Gets the command that switches between German and English.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLanguage { get; }

    /// <summary>Gets the latest scan, scoped to the explicitly selected workspace source.</summary>
    public MarkdownScanResult? Scan
    {
        get => _scan;
        private set
        {
            this.RaiseAndSetIfChanged(ref _scan, value);
            this.RaisePropertyChanged(nameof(ScanSummary));
            if (value?.Status == ScanStatus.Complete) SelectedDocument = value.Documents.FirstOrDefault();
        }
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
    public ObservableCollection<WorkspaceStore.SourceGrant> Sources { get; } = new();
    /// <summary>Current bounded full-text search results.</summary>
    public ObservableCollection<SearchHit> SearchHits { get; } = new();
    /// <summary>Selected granted source.</summary>
    public WorkspaceStore.SourceGrant? SelectedSource { get => _selectedSource; set => this.RaiseAndSetIfChanged(ref _selectedSource, value); }
    /// <summary>Selected search result.</summary>
    public SearchHit? SelectedHit { get => _selectedHit; set => this.RaiseAndSetIfChanged(ref _selectedHit, value); }
    /// <summary>Search expression, limited by the store to eight literal terms.</summary>
    public string SearchQuery { get => _searchQuery; set => this.RaiseAndSetIfChanged(ref _searchQuery, value); }
    /// <summary>Localized-neutral status for workspace and search operations.</summary>
    public string ExplorerStatus { get => _explorerStatus; private set => this.RaiseAndSetIfChanged(ref _explorerStatus, value); }
    /// <summary>Stops watcher and periodic reconciliation jobs when the explorer window closes.</summary>
    public void DisposeSourceWatchers()
    {
        MarkdownSourceReconciler[] reconcilers;
        lock (_stateGate) { reconcilers = _reconcilers.Values.ToArray(); _reconcilers.Clear(); }
        foreach (var reconciler in reconcilers) reconciler.Dispose();
    }

    /// <summary>Stops all reconciliation tasks asynchronously without blocking a window transition.</summary>
    public async Task DisposeSourceWatchersAsync()
    {
        var reconcilers = await OnUiAsync(() =>
        {
            lock (_stateGate) { var values = _reconcilers.Values.ToArray(); _reconcilers.Clear(); return values; }
        });
        await DisposeReconcilersAsync(reconcilers).ConfigureAwait(false);
    }

    private static async Task DisposeReconcilersAsync(IEnumerable<MarkdownSourceReconciler> reconcilers)
    {
        var values = reconcilers.ToArray();
        foreach (var reconciler in values) reconciler.Dispose();
        foreach (var reconciler in values)
        {
            try { await reconciler.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { }
        }
    }

    /// <summary>Opens only the folder explicitly selected by the user; a random ID is kept in a local marker for reopening.</summary>
    public Task OpenWorkspaceAsync(string root, CancellationToken cancellationToken = default) =>
        OpenWorkspaceCoreAsync(root, cancellationToken, operationSession: null);

    private async Task OpenWorkspaceCoreAsync(string root, CancellationToken cancellationToken, OperationSession? operationSession)
    {
        int openAttempt;
        lock (_workspaceOpenGate) openAttempt = ++_workspaceOpenAttempt;
        var fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot)) throw new DirectoryNotFoundException("Der ausgewählte Workspace-Ordner ist nicht verfügbar.");
        MarkdownSourceScanner.ValidateExplicitRoot(fullRoot);
        var marker = Path.Combine(fullRoot, ".maiksb-workspace-id");
        string id;
        try { id = (await File.ReadAllTextAsync(marker, cancellationToken)).Trim(); WorkspaceId.Parse(id); }
        catch (FileNotFoundException)
        {
            id = WorkspaceId.Create().Value;
            try { await using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None); await using var writer = new StreamWriter(file); await writer.WriteAsync(id.AsMemory(), cancellationToken); }
            catch (IOException) { id = (await File.ReadAllTextAsync(marker, cancellationToken)).Trim(); WorkspaceId.Parse(id); }
        }
        var store = await _storeFactory.OpenAsync(fullRoot, WorkspaceId.Parse(id), cancellationToken);
        var grants = await store.GetEnabledSourcesAsync(cancellationToken);
        var visibleGrants = new List<WorkspaceStore.SourceGrant>();
        var newReconcilers = new Dictionary<string, MarkdownSourceReconciler>(StringComparer.Ordinal);
        var unavailableIds = new HashSet<string>(StringComparer.Ordinal);
        var committed = false;
        var previousReconcilers = Array.Empty<MarkdownSourceReconciler>();
        try
        {
            foreach (var grant in grants)
            {
                if (RootsOverlap(fullRoot, grant.Root))
                {
                    unavailableIds.Add(grant.SourceId);
                    try
                    {
                        await store.DisableSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
                        try { await store.CleanupRevokedSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false); }
                        catch (Exception) { /* Excluded grants stay hidden even if stale index cleanup is unavailable. */ }
                    }
                    catch (Exception) { /* Keep the unsafe scope hidden and still open the explicit workspace. */ }
                    continue;
                }
                visibleGrants.Add(grant);
                if (!Directory.Exists(grant.Root))
                {
                    unavailableIds.Add(grant.SourceId);
                    continue;
                }
                try { newReconcilers[grant.SourceId] = new MarkdownSourceReconciler(store, grant, _scanner); }
                catch (Exception error) when (IsSourceUnavailable(error)) { unavailableIds.Add(grant.SourceId); }
            }
            if (WorkspaceOpenPreparedOverride is { } prepared)
                await prepared(newReconcilers.Values.ToArray()).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentWorkspaceOpenAttempt(openAttempt) || !CanApplyOperationResult(operationSession, cancellationToken)) return;

            await OnUiAsync(() =>
            {
                lock (_workspaceOpenGate)
                {
                    if (openAttempt != _workspaceOpenAttempt || !CanApplyOperationResult(operationSession, cancellationToken)) return;
                    Interlocked.Increment(ref _workspaceEpoch);
                    lock (_stateGate)
                    {
                        previousReconcilers = _reconcilers.Values.ToArray();
                        _reconcilers.Clear();
                        _store = store;
                        _excludedSourceIds.Clear();
                        _revokingSourceIds.Clear();
                        foreach (var sourceId in unavailableIds) _excludedSourceIds.Add(sourceId);
                        _sourceEpochs.Clear();
                        foreach (var (sourceId, reconciler) in newReconcilers) _reconcilers[sourceId] = reconciler;
                    }
                    WorkspacePath = fullRoot;
                    Sources.Clear(); SearchHits.Clear();
                    Scan = null; SelectedDocument = null; _selectedDocumentSourceId = null;
                    SelectedHit = null; SelectedSource = null;
                    _lastCompleteScan = null; this.RaisePropertyChanged(nameof(LastCompleteScan));
                    foreach (var grant in visibleGrants) Sources.Add(grant);
                    this.RaisePropertyChanged(nameof(IsWorkspaceOpen));
                    this.RaisePropertyChanged(nameof(WorkspaceHeader));
                    ExplorerStatus = Copy.WorkspaceLabel + ": " + Path.GetFileName(fullRoot);
                    committed = true;
                }
            });

            if (committed) await DisposeReconcilersAsync(previousReconcilers).ConfigureAwait(false);
        }
        finally
        {
            if (!committed) await DisposeReconcilersAsync(newReconcilers.Values.ToArray()).ConfigureAwait(false);
        }
    }

    /// <summary>Indexes a source only after explicit picker selection and a complete bounded scan.</summary>
    public Task ImportFolderAsync(string folder, CancellationToken cancellationToken = default) =>
        ImportFolderCoreAsync(folder, cancellationToken, operationSession: null);

    private async Task ImportFolderCoreAsync(string folder, CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var (store, epoch) = CaptureWorkspace();
        if (store is null)
        {
            var preview = await _scanner.ScanAsync(folder, cancellationToken, _scanProgress).ConfigureAwait(false);
            await ApplyScanResultAsync(preview, epoch: epoch, operationSession: operationSession, cancellationToken: cancellationToken);
            return;
        }
        var root = Path.GetFullPath(folder);
        var workspaceRoot = await OnUiAsync(() => WorkspacePath);
        if (workspaceRoot is not null && RootsOverlap(root, workspaceRoot))
        {
            await ApplyScanResultAsync(new MarkdownScanResult(ScanStatus.Excluded, Array.Empty<MarkdownDocument>(), "workspace-source-overlap"), epoch: epoch,
                expectedStore: store, operationSession: operationSession, cancellationToken: cancellationToken);
            return;
        }
        var result = await _scanner.ScanAsync(root, cancellationToken, _scanProgress).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent(store, epoch)) return;
        string? sourceId = null;
        if (result.Status == ScanStatus.Complete)
        {
            var existingGrants = await store.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false);
            if (!IsCurrent(store, epoch)) return;
            var grant = existingGrants.FirstOrDefault(item => SamePath(item.Root, root));
            if (grant is null)
            {
                grant = new WorkspaceStore.SourceGrant(Guid.NewGuid().ToString("N"), root);
                await store.GrantSourceAsync(grant.SourceId, root, cancellationToken).ConfigureAwait(false);
                if (!IsCurrent(store, epoch)) return;
                cancellationToken.ThrowIfCancellationRequested();
                await OnUiAsync(() => { if (IsCurrent(store, epoch) && CanApplyOperationResult(operationSession, cancellationToken)) Sources.Add(grant); });
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var reconciler = new MarkdownSourceReconciler(store, grant, _scanner);
                    lock (_stateGate) _reconcilers[grant.SourceId] = reconciler;
                }
                catch (Exception error) when (IsSourceUnavailable(error)) { lock (_stateGate) _excludedSourceIds.Add(grant.SourceId); }
            }
            sourceId = grant.SourceId;
            await store.IndexCompleteSourceAsync(grant.SourceId, result, cancellationToken).ConfigureAwait(false);
        }
        await ApplyScanResultAsync(result, sourceId, epoch, store, operationSession: operationSession, cancellationToken: cancellationToken);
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
                    _sourceEpochs.GetValueOrDefault(hit.SourceId) == captured && !_excludedSourceIds.Contains(hit.SourceId) &&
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
        var grant = await OnUiAsync(() => SelectedSource);
        if (grant is null) return;
        var (store, epoch) = CaptureWorkspace();
        if (store is null) return;
        MarkdownSourceReconciler? reconciler;
        lock (_stateGate) _reconcilers.TryGetValue(grant.SourceId, out reconciler);
        if (reconciler is null)
        {
            await ApplyScanResultAsync(new MarkdownScanResult(ScanStatus.Unreachable, Array.Empty<MarkdownDocument>(), "source-unavailable"), grant.SourceId, epoch, store,
                operationSession: operationSession, cancellationToken: cancellationToken);
            return;
        }
        var result = await reconciler.ReconcileAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent(store, epoch) || !await IsGrantEnabledAsync(store, grant.SourceId, cancellationToken).ConfigureAwait(false)) return;
        await ApplyScanResultAsync(result, grant.SourceId, epoch, store, operationSession: operationSession, cancellationToken: cancellationToken);
    }

    /// <summary>Hides the source authoritatively before removing it from the UI and retryable index cleanup.</summary>
    public Task RevokeSelectedSourceAsync(CancellationToken cancellationToken = default) =>
        RevokeSelectedSourceCoreAsync(cancellationToken, operationSession: null);

    private async Task RevokeSelectedSourceCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var (store, epoch) = CaptureWorkspace();
        var grant = await OnUiAsync(() => SelectedSource);
        if (store is null || grant is null) return;
        lock (_stateGate)
        {
            _revokingSourceIds.Add(grant.SourceId);
            _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
        }
        try { await store.DisableSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false); }
        catch
        {
            lock (_stateGate)
            {
                _revokingSourceIds.Remove(grant.SourceId);
                _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
            }
            throw;
        }
        lock (_stateGate) _sourceEpochs[grant.SourceId] = _sourceEpochs.GetValueOrDefault(grant.SourceId) + 1;
        MarkdownSourceReconciler? reconciler = null;
        await OnUiAsync(() =>
        {
            if (!IsCurrent(store, epoch)) return;
            Sources.Remove(grant);
            for (var i = SearchHits.Count - 1; i >= 0; i--)
                if (SearchHits[i].SourceId == grant.SourceId) SearchHits.RemoveAt(i);
            if (SelectedHit?.SourceId == grant.SourceId) SelectedHit = null;
            if (SelectedSource?.SourceId == grant.SourceId) SelectedSource = null;
            if (_selectedDocumentSourceId == grant.SourceId)
            {
                Scan = null; SelectedDocument = null; _selectedDocumentSourceId = null;
            }
            lock (_stateGate) _reconcilers.Remove(grant.SourceId, out reconciler);
        });
        if (reconciler is not null)
        {
            reconciler.Dispose();
            try { await reconciler.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { }
        }
        try
        {
            if (RevokedSourceCleanupOverride is { } cleanup) await cleanup(store, grant.SourceId, cancellationToken).ConfigureAwait(false);
            else await store.CleanupRevokedSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) { /* A disabled grant stays hidden; a later workspace open/rebuild can retry cleanup. */ }
        if (IsCurrent(store, epoch) && CanApplyOperationResult(operationSession, cancellationToken))
            await SearchCoreAsync(cancellationToken, operationSession).ConfigureAwait(false);
    }

    /// <summary>Opens a hit only if current source permission and file revision still match the indexed revision.</summary>
    public Task<bool> OpenSelectedHitAsync(CancellationToken cancellationToken = default) =>
        OpenSelectedHitCoreAsync(cancellationToken, operationSession: null);

    private async Task<bool> OpenSelectedHitCoreAsync(CancellationToken cancellationToken, OperationSession? operationSession)
    {
        var (store, epoch) = CaptureWorkspace();
        var hit = await OnUiAsync(() => SelectedHit);
        if (store is null || hit is null) return false;
        int sourceEpoch;
        lock (_stateGate)
        {
            if (_excludedSourceIds.Contains(hit.SourceId)) return false;
            sourceEpoch = _sourceEpochs.GetValueOrDefault(hit.SourceId);
        }
        var enabledSources = await store.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false);
        if (!IsCurrent(store, epoch)) return false;
        var grant = enabledSources.FirstOrDefault(source => source.SourceId == hit.SourceId);
        if (grant is null) return false;
        var scan = await _scanner.ScanAsync(grant.Root, cancellationToken).ConfigureAwait(false);
        if (!IsCurrent(store, epoch)) return false;
        if (!(await store.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false)).Any(source => source.SourceId == hit.SourceId)) return false;
        lock (_stateGate)
            if (_sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || _excludedSourceIds.Contains(hit.SourceId) || _revokingSourceIds.Contains(hit.SourceId)) return false;
        var document = scan.Status == ScanStatus.Complete ? scan.Documents.FirstOrDefault(item => item.RelativePath == hit.RelativePath) : null;
        if (document is null) return false;
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document.Content))).ToLowerInvariant();
        if (!string.Equals(revision, hit.Revision, StringComparison.Ordinal))
        {
            MarkdownSourceReconciler? reconciler;
            lock (_stateGate) _reconcilers.TryGetValue(grant.SourceId, out reconciler);
            if (reconciler is not null) await reconciler.ReconcileAsync(cancellationToken).ConfigureAwait(false);
            await OnUiAsync(() => { if (IsCurrent(store, epoch) && CanApplyOperationResult(operationSession, cancellationToken)) ExplorerStatus = Copy.IndexRefreshed; });
            return false;
        }
        if (OpenHitBeforeCommitOverride is { } beforeCommit)
            await beforeCommit(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent(store, epoch) ||
            !(await store.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false)).Any(source => source.SourceId == hit.SourceId)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateGate)
            if (_sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || _excludedSourceIds.Contains(hit.SourceId) || _revokingSourceIds.Contains(hit.SourceId)) return false;
        await ApplyScanResultAsync(scan, grant.SourceId, epoch, store, sourceEpoch, operationSession, cancellationToken).ConfigureAwait(false);
        var opened = false;
        await OnUiAsync(() =>
        {
            lock (_stateGate)
                if (_sourceEpochs.GetValueOrDefault(hit.SourceId) != sourceEpoch || _excludedSourceIds.Contains(hit.SourceId) || _revokingSourceIds.Contains(hit.SourceId)) return;
            if (!IsCurrent(store, epoch) || !CanApplyOperationResult(operationSession, cancellationToken)) return;
            SelectedDocument = document;
            _selectedDocumentSourceId = hit.SourceId;
            opened = true;
        });
        return opened;
    }

    /// <summary>Gets a localized summary without exposing local paths.</summary>
    public string ScanSummary => Scan is null ? string.Empty : Scan.Status switch
    {
        ScanStatus.Complete => string.Format(Copy.ScanComplete, Scan.Documents.Count),
        ScanStatus.Incomplete => Copy.ScanIncomplete,
        ScanStatus.Unreachable => Copy.ScanUnreachable,
        ScanStatus.Excluded => Copy.ScanExcluded,
        ScanStatus.Cancelled => Copy.ScanCancelled,
        _ => Copy.ScanFailed
    };

    /// <summary>Shows a safe UI outcome for a picker failure, cancellation, or invalid URI.</summary>
    public async Task RecordImportOutcomeAsync(ScanStatus status, string? errorCode = null) =>
        await ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode), epoch: Volatile.Read(ref _workspaceEpoch));

    private async Task ApplyScanResultAsync(MarkdownScanResult result, string? sourceId = null, int? epoch = null,
        WorkspaceStore? expectedStore = null, int? expectedSourceEpoch = null, OperationSession? operationSession = null,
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
                        _excludedSourceIds.Contains(sourceId) || _revokingSourceIds.Contains(sourceId)) return;
            }
            Scan = result;
            if (result.Status == ScanStatus.Complete)
            {
                _selectedDocumentSourceId = sourceId;
                _lastCompleteScan = result;
                this.RaisePropertyChanged(nameof(LastCompleteScan));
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

    private (WorkspaceStore? Store, int Epoch) CaptureWorkspace()
    {
        lock (_stateGate) return (_store, Volatile.Read(ref _workspaceEpoch));
    }

    private bool IsCurrent(WorkspaceStore store, int epoch)
    {
        lock (_stateGate) return epoch == Volatile.Read(ref _workspaceEpoch) && ReferenceEquals(_store, store);
    }

    private bool IsCurrentWorkspaceOpenAttempt(int attempt)
    {
        lock (_workspaceOpenGate) return attempt == _workspaceOpenAttempt;
    }

    private static async Task<bool> IsGrantEnabledAsync(WorkspaceStore store, string sourceId, CancellationToken cancellationToken) =>
        (await store.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false)).Any(source => source.SourceId == sourceId);

    private static bool SamePath(string left, string right) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), PathComparison);

    private static bool RootsOverlap(string left, string right) => IsWithin(left, right) || IsWithin(right, left);

    private static bool IsWithin(string parent, string candidate)
    {
        var normalizedParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        if (string.Equals(normalizedParent, normalizedCandidate, PathComparison)) return true;
        var prefix = Path.EndsInDirectorySeparator(normalizedParent) ? normalizedParent : normalizedParent + Path.DirectorySeparatorChar;
        return normalizedCandidate.StartsWith(prefix, PathComparison);
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static bool IsSourceUnavailable(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or PlatformNotSupportedException;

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
