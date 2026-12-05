using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI;
using System.Reactive.Disposables;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Sources;
using Avalonia.Threading;
using Avalonia.Controls;
using MaiksB.Studio.Persistence;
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
    private WorkspaceStore.SearchHit? _selectedHit;
    private string _explorerStatus = string.Empty;
    private readonly Dictionary<string, MarkdownSourceReconciler> _reconcilers = new(StringComparer.Ordinal);

    /// <summary>Creates the shell state and its language-toggle command.</summary>
    public WorkspaceViewModel() : this(new MarkdownSourceScanner()) { }

    /// <summary>Creates the shell with its testable Markdown scanner.</summary>
    public WorkspaceViewModel(MarkdownSourceScanner scanner, IProgress<string>? scanProgress = null)
    {
        _scanner = scanner;
        _scanProgress = scanProgress;
        ToggleLanguage = ReactiveCommand.Create(() =>
        {
            Language = Language == UiLanguage.Deutsch ? UiLanguage.English : UiLanguage.Deutsch;
        });

        this.WhenActivated(disposables =>
            this.WhenAnyValue(viewModel => viewModel.Language)
                .Select(WorkspaceCopy.For)
                .Subscribe(copy => Copy = copy)
                .DisposeWith(disposables));
    }

    /// <summary>Gets the activation owner for view-bound subscriptions.</summary>
    public ViewModelActivator Activator { get; } = new();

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
    public ObservableCollection<WorkspaceStore.SearchHit> SearchHits { get; } = new();
    /// <summary>Selected granted source.</summary>
    public WorkspaceStore.SourceGrant? SelectedSource { get => _selectedSource; set => this.RaiseAndSetIfChanged(ref _selectedSource, value); }
    /// <summary>Selected search result.</summary>
    public WorkspaceStore.SearchHit? SelectedHit { get => _selectedHit; set => this.RaiseAndSetIfChanged(ref _selectedHit, value); }
    /// <summary>Search expression, limited by the store to eight literal terms.</summary>
    public string SearchQuery { get => _searchQuery; set => this.RaiseAndSetIfChanged(ref _searchQuery, value); }
    /// <summary>Localized-neutral status for workspace and search operations.</summary>
    public string ExplorerStatus { get => _explorerStatus; private set => this.RaiseAndSetIfChanged(ref _explorerStatus, value); }
    /// <summary>Shows a localized safe error without logging the path or query.</summary>
    public void ReportExplorerError() => ExplorerStatus = Copy.ScanFailed;

    /// <summary>Stops watcher and periodic reconciliation jobs when the explorer window closes.</summary>
    public void DisposeSourceWatchers()
    {
        foreach (var reconciler in _reconcilers.Values) reconciler.Dispose();
        _reconcilers.Clear();
    }

    /// <summary>Opens only the folder explicitly selected by the user; a random ID is kept in a local marker for reopening.</summary>
    public async Task OpenWorkspaceAsync(string root, CancellationToken cancellationToken = default)
    {
        var fullRoot = Path.GetFullPath(root);
        Directory.CreateDirectory(fullRoot);
        var marker = Path.Combine(fullRoot, ".maiksb-workspace-id");
        string id;
        try { id = (await File.ReadAllTextAsync(marker, cancellationToken)).Trim(); WorkspaceId.Parse(id); }
        catch (FileNotFoundException)
        {
            id = WorkspaceId.Create().Value;
            try { await using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None); await using var writer = new StreamWriter(file); await writer.WriteAsync(id.AsMemory(), cancellationToken); }
            catch (IOException) { id = (await File.ReadAllTextAsync(marker, cancellationToken)).Trim(); WorkspaceId.Parse(id); }
        }
        var store = await WorkspaceStore.OpenAsync(fullRoot, WorkspaceId.Parse(id), cancellationToken);
        foreach (var reconciler in _reconcilers.Values) reconciler.Dispose();
        _reconcilers.Clear(); _store = store; WorkspacePath = fullRoot; Sources.Clear(); SearchHits.Clear();
        Scan = null; SelectedDocument = null; _lastCompleteScan = null; this.RaisePropertyChanged(nameof(LastCompleteScan));
        foreach (var grant in await store.GetEnabledSourcesAsync(cancellationToken))
        {
            Sources.Add(grant);
            _reconcilers[grant.SourceId] = new MarkdownSourceReconciler(store, grant, _scanner);
        }
        this.RaisePropertyChanged(nameof(IsWorkspaceOpen));
        this.RaisePropertyChanged(nameof(WorkspaceHeader));
        ExplorerStatus = Copy.WorkspaceLabel + ": " + Path.GetFileName(fullRoot);
    }

    /// <summary>Indexes a source only after explicit picker selection and a complete bounded scan.</summary>
    public async Task ImportFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        var result = await _scanner.ScanAsync(folder, cancellationToken, _scanProgress);
        if (result.Status == ScanStatus.Complete && _store is not null)
        {
            var root = Path.GetFullPath(folder);
            var grant = Sources.FirstOrDefault(item => string.Equals(item.Root, root, StringComparison.Ordinal));
            if (grant is null)
            {
                grant = new WorkspaceStore.SourceGrant(Guid.NewGuid().ToString("N"), root);
                await _store.GrantSourceAsync(grant.SourceId, root, cancellationToken).ConfigureAwait(false);
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => Sources.Add(grant));
                _reconcilers[grant.SourceId] = new MarkdownSourceReconciler(_store, grant, _scanner);
            }
            await _store.IndexCompleteSourceAsync(grant.SourceId, result, cancellationToken).ConfigureAwait(false);
        }
        await ApplyScanResultAsync(result);
    }

    /// <summary>Searches only this workspace, with scope fixed to its opaque identity.</summary>
    public async Task SearchAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null) { ExplorerStatus = Copy.WorkspaceClosed; return; }
        var hits = await _store.SearchAsync(SearchQuery, cancellationToken: cancellationToken).ConfigureAwait(false);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { SearchHits.Clear(); foreach (var hit in hits) SearchHits.Add(hit); });
        ExplorerStatus = string.Format(Copy.SearchResults, hits.Count);
    }

    /// <summary>Reconciles the selected source through the same bounded full scan as watcher hints.</summary>
    public async Task ReindexAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedSource is null || !_reconcilers.TryGetValue(SelectedSource.SourceId, out var reconciler)) return;
        var result = await reconciler.ReconcileAsync(cancellationToken).ConfigureAwait(false);
        await ApplyScanResultAsync(result);
    }

    /// <summary>Hides the source authoritatively before removing it from the UI and retryable index cleanup.</summary>
    public async Task RevokeSelectedSourceAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null || SelectedSource is null) return;
        var grant = SelectedSource;
        await _store.RevokeSourceAsync(grant.SourceId, cancellationToken).ConfigureAwait(false);
        if (_reconcilers.Remove(grant.SourceId, out var reconciler)) reconciler.Dispose();
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { Sources.Remove(grant); SelectedSource = null; Scan = null; SelectedDocument = null; });
        await SearchAsync(cancellationToken);
    }

    /// <summary>Opens a hit only if current source permission and file revision still match the indexed revision.</summary>
    public async Task<bool> OpenSelectedHitAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null || SelectedHit is null) return false;
        var hit = SelectedHit;
        var grant = (await _store.GetEnabledSourcesAsync(cancellationToken)).FirstOrDefault(source => source.SourceId == hit.SourceId);
        if (grant is null) return false;
        var scan = await _scanner.ScanAsync(grant.Root, cancellationToken).ConfigureAwait(false);
        if (!(await _store.GetEnabledSourcesAsync(cancellationToken).ConfigureAwait(false)).Any(source => source.SourceId == hit.SourceId)) return false;
        var document = scan.Status == ScanStatus.Complete ? scan.Documents.FirstOrDefault(item => item.RelativePath == hit.RelativePath) : null;
        if (document is null) return false;
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document.Content))).ToLowerInvariant();
        if (!string.Equals(revision, hit.Revision, StringComparison.Ordinal))
        {
            if (_reconcilers.TryGetValue(grant.SourceId, out var reconciler)) await reconciler.ReconcileAsync(cancellationToken).ConfigureAwait(false);
            ExplorerStatus = Copy.IndexRefreshed;
            return false;
        }
        await ApplyScanResultAsync(scan);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => SelectedDocument = document);
        return true;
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
    public Task RecordImportOutcomeAsync(ScanStatus status, string? errorCode = null) =>
        ApplyScanResultAsync(new MarkdownScanResult(status, Array.Empty<MarkdownDocument>(), errorCode));

    private async Task ApplyScanResultAsync(MarkdownScanResult result)
    {
        void Apply()
        {
            Scan = result;
            if (result.Status == ScanStatus.Complete)
            {
                _lastCompleteScan = result;
                this.RaisePropertyChanged(nameof(LastCompleteScan));
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Apply();
            return;
        }
        await Dispatcher.UIThread.InvokeAsync(Apply);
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
        }
    }
}
