using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Localization;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Runtime.ExceptionServices;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the local search query, revision-bound results, selection, and their UI-thread handoff.</summary>
public sealed partial class SearchViewModel : ReactiveObject, IActivatableViewModel
{
    private enum SearchStatusKind { Empty, WorkspaceClosed, NoSourcesSelected, Results, ExpectedFailure, UnexpectedFailure }
    private readonly record struct SearchStatusValue(SearchStatusKind Kind, int ResultCount = 0);

    /// <summary>Safe failure category for the most recent admitted search operation.</summary>
    public enum SearchOperationError
    {
        /// <summary>A rejected query or expected adapter/workspace failure.</summary>
        Expected,
        /// <summary>An unexpected adapter or runtime failure.</summary>
        Unexpected
    }

    private readonly SearchDocuments _searchDocuments;
    private readonly WorkspacePresentationContext _workspace;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private readonly ObservableCollection<SearchResultPresentation> _presentedResults = new();
    private readonly ReadOnlyObservableCollection<SearchResultPresentation> _presentedResultsView;
    private readonly ObservableCollection<SearchSourceFilterOption> _sourceOptions = [];
    private readonly ReadOnlyObservableCollection<SearchSourceFilterOption> _sourceOptionsView;
    private IReadOnlyDictionary<string, string>? _sourceContexts;
    private string _searchQuery = string.Empty;
    private SearchHit? _selectedHit;
    private bool _updatingPresentedResults;
    private SearchStatusValue _status;
    private SearchOperationError? _operationError;
    private bool _isAllSources = true;
    private int _filterGeneration;
    private CancellationTokenSource _filterChanged = new();

    internal SearchViewModel(SearchDocuments searchDocuments, WorkspacePresentationContext workspace,
        WorkspaceOperationLifecycle operations, IUiDispatcher dispatcher,
        MaiksB.Studio.Core.Models.EmbedSelectedSearchHitWithCache? embedding = null, SearchWithLocalQueryEmbedding? hybrid = null)
    {
        _searchDocuments = searchDocuments ?? throw new ArgumentNullException(nameof(searchDocuments));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _presentedResultsView = new ReadOnlyObservableCollection<SearchResultPresentation>(_presentedResults);
        _sourceOptionsView = new ReadOnlyObservableCollection<SearchSourceFilterOption>(_sourceOptions);
        Results.CollectionChanged += OnResultsChanged;

        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        SearchCommand = ReactiveCommand.CreateFromTask(token =>
            _operations.RunAsync((ct, session) => SearchAsync(ct, session), token, ReportUnexpected, ClearStatus), idle);
        InitializeEmbedding(embedding, idle);
        InitializeHybrid(hybrid, idle);
        RefreshSourceOptions();

        this.WhenActivated(disposables =>
        {
            Disposable.Create(InvalidateHybrid).DisposeWith(disposables);
            Disposable.Create(() => StopSearchSnapshotObservation(hybrid: false)).DisposeWith(disposables);
            _workspace.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ =>
                {
                    RaiseSearchLabels();
                    RaiseEmbeddingLabels();
                    RaiseHybridLabels();
                    RefreshSourceLabels();
                })
                .DisposeWith(disposables);
            _workspace.WhenAnyValue(owner => owner.Sources)
                .Subscribe(_ =>
                {
                    InvalidateEmbedding();
                    _sourceContexts = null;
                    RefreshSourceLabels();
                    RefreshSourceOptions();
                    CheckFtsSnapshotScope();
                })
                .DisposeWith(disposables);
        });
    }

    /// <summary>Owns subscriptions needed while the modular search view is active.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>The bounded literal query for the current workspace.</summary>
    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (_searchQuery == value) return;
            this.RaiseAndSetIfChanged(ref _searchQuery, value);
            InvalidateHybrid();
        }
    }

    /// <summary>The bounded, revision-bound results of the last completed search.</summary>
    public ObservableCollection<SearchHit> Results { get; } = new();

    /// <summary>UI-only result rows that retain each original SearchHit for selection and opening.</summary>
    public ReadOnlyObservableCollection<SearchResultPresentation> PresentedResults => _presentedResultsView;

    /// <summary>Current granted source choices; identifiers are presentation state and are revalidated before use.</summary>
    public ReadOnlyObservableCollection<SearchSourceFilterOption> SourceOptions => _sourceOptionsView;

    /// <summary>When true, search uses all currently visible grants. False uses only checked choices.</summary>
    public bool IsAllSources
    {
        get => _isAllSources;
        set
        {
            if (_isAllSources == value) return;
            this.RaiseAndSetIfChanged(ref _isAllSources, value);
            OnFilterChanged();
        }
    }

    /// <summary>Localized label for all-granted-source mode.</summary>
    public string SearchAllSourcesLabel => _workspace.Copy.SearchAllSources;
    /// <summary>Localized label for selected-source mode.</summary>
    public string SearchSelectedSourcesLabel => _workspace.Copy.SearchSelectedSources;
    /// <summary>Localized heading for the source choices.</summary>
    public string SearchSourceFilterHeading => _workspace.Copy.SearchSourceFilterHeading;

    /// <summary>The currently selected hit, passed explicitly to the shell's document-opening boundary.</summary>
    public SearchHit? SelectedHit
    {
        get => _selectedHit;
        set
        {
            if (!ReferenceEquals(_selectedHit, value))
            {
                this.RaiseAndSetIfChanged(ref _selectedHit, value);
                this.RaisePropertyChanged(nameof(SelectedResult));
                InvalidateEmbedding();
            }
        }
    }

    /// <summary>The selected UI row; setting it preserves the original SearchHit as the command value.</summary>
    public SearchResultPresentation? SelectedResult
    {
        get => FindPresentation(_selectedHit);
        set
        {
            if (!_updatingPresentedResults && !ReferenceEquals(_selectedHit, value?.Hit))
                SelectedHit = value?.Hit;
        }
    }

    /// <summary>Localized search result count or safe search status.</summary>
    public string Status => FormatStatus(_workspace.Copy, _status);

    /// <summary>Failure category kept with the search presentation, without exposing exception data.</summary>
    public SearchOperationError? OperationError
    {
        get => _operationError;
        private set => this.RaiseAndSetIfChanged(ref _operationError, value);
    }

    /// <summary>Localized label for the search action.</summary>
    public string SearchLabel => _workspace.Copy.Search;

    /// <summary>Localized hint for the bounded search expression.</summary>
    public string SearchPlaceholder => _workspace.Copy.SearchPlaceholder;

    /// <summary>Localized heading for the result list.</summary>
    public string ResultsLabel => _workspace.Copy.SearchResultsTab;

    /// <summary>Runs the authorized read-only search through the shared window operation lifecycle.</summary>
    public ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> SearchCommand { get; }

    internal void ClearForWorkspaceChange()
    {
        // Adoption publishes the new root and Sources snapshot atomically without a Sources property event.
        InvalidateEmbedding();
        StopSearchSnapshotObservation(hybrid: false, resetNotice: true);
        _sourceContexts = null;
        AdvanceFilterGeneration();
        _isAllSources = true;
        foreach (var option in _sourceOptions) option.SetSelectedWithoutNotification(false);
        _sourceOptions.Clear();
        RefreshSourceOptions(invalidateIfChanged: false);
        var selectedChanged = _selectedHit is not null;
        var selectedResultChanged = FindPresentation(_selectedHit) is not null;
        var statusChanged = _status.Kind != SearchStatusKind.Empty;
        var errorChanged = _operationError is not null;
        _selectedHit = null;
        _status = default;
        _operationError = null;
        List<Exception>? failures = null;
        void Publish(Action notification)
        {
            try { notification(); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        Publish(Results.Clear);
        Publish(() => this.RaisePropertyChanged(nameof(IsAllSources)));
        Publish(() => this.RaisePropertyChanged(nameof(SourceOptions)));
        if (selectedChanged) Publish(() => this.RaisePropertyChanged(nameof(SelectedHit)));
        if (selectedResultChanged) Publish(() => this.RaisePropertyChanged(nameof(SelectedResult)));
        if (statusChanged) Publish(() => this.RaisePropertyChanged(nameof(Status)));
        if (errorChanged) Publish(() => this.RaisePropertyChanged(nameof(OperationError)));
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Search workspace reset observers failed.", failures);
    }

    internal bool IsSelected(SearchHit hit) => Equals(SelectedHit, hit) && IsWithinCurrentFilter(hit.SourceId);

    internal SourceGrant[] CaptureOpenScope() => _workspace.CaptureOpenScope(CurrentRequestedSourceIds());

    internal void RemoveSource(string sourceId)
    {
        var option = _sourceOptions.FirstOrDefault(item => item.SourceId == sourceId);
        if (option is not null)
        {
            AdvanceFilterGeneration();
            _sourceOptions.Remove(option);
            ClearResultsAndSelection();
        }
        var selectedChanged = _selectedHit?.SourceId == sourceId;
        if (selectedChanged) _selectedHit = null;
        List<Exception>? failures = null;
        for (var index = Results.Count - 1; index >= 0; index--)
        {
            if (Results[index].SourceId != sourceId) continue;
            try { Results.RemoveAt(index); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (selectedChanged)
        {
            try { this.RaisePropertyChanged(nameof(SelectedHit)); }
            catch (Exception error) { (failures ??= []).Add(error); }
            try { this.RaisePropertyChanged(nameof(SelectedResult)); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Search source reset observers failed.", failures);
    }

    private async Task SearchAsync(CancellationToken cancellationToken, WorkspaceOperationSession operationSession)
    {
        var request = await _dispatcher.InvokeAsync(() =>
        {
            var requested = CurrentRequestedSourceIds();
            return (Capture: _workspace.CaptureSearchScope(requested), Requested: requested, Grants: _workspace.CaptureOpenScope(requested),
                Generation: _filterGeneration, AllSources: _isAllSources,
                Linked: CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _filterChanged.Token), Query: SearchQuery);
        });
        using var linked = request.Linked;
        var searchToken = linked.Token;
        var capture = request.Capture;
        if (capture is null)
        {
            await ApplyStatusAsync(SearchStatusKind.WorkspaceClosed, null, operationSession, cancellationToken);
            return;
        }

        if (!request.AllSources && request.Requested.Length == 0)
        {
            await ApplyStatusAsync(SearchStatusKind.NoSourcesSelected, null, operationSession, cancellationToken, capture, request.Generation);
            return;
        }
        SearchOutcome outcome;
        try
        {
            outcome = await _searchDocuments.ExecuteAsync(capture.Session, capture.Session.Id, request.Query, 20,
                capture.AllowedSourceIds, searchToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (searchToken.IsCancellationRequested) { return; }
        catch
        {
            await ApplyStatusAsync(SearchStatusKind.UnexpectedFailure, SearchOperationError.Unexpected,
                operationSession, searchToken, capture, request.Generation);
            return;
        }

        if (searchToken.IsCancellationRequested) return;
        switch (outcome)
        {
            case SearchCancelled:
                return;
            case SearchFailed:
                await ApplyStatusAsync(SearchStatusKind.ExpectedFailure, SearchOperationError.Expected,
                    operationSession, searchToken, capture, request.Generation);
                return;
            case SearchSucceeded:
                break;
            default:
                await ApplyStatusAsync(SearchStatusKind.UnexpectedFailure, SearchOperationError.Unexpected,
                    operationSession, searchToken, capture, request.Generation);
                return;
        }

        var hits = ((SearchSucceeded)outcome).Hits;
        // Filter cancellation is nested inside RunAsync's operation token and must be consumed here.
        try { searchToken.ThrowIfCancellationRequested(); }
        catch (OperationCanceledException) when (searchToken.IsCancellationRequested) { return; }
        await _dispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(operationSession, searchToken) || request.Generation != _filterGeneration ||
                !_workspace.TryFilterCurrentHits(capture, hits, out var safeHits)) return;
            Results.Clear();
            foreach (var hit in safeHits.Take(20)) Results.Add(hit);
            if (SelectedHit is not null && !Results.Contains(SelectedHit)) SelectedHit = null;
            SetStatus(new SearchStatusValue(SearchStatusKind.Results, Results.Count));
            StartSearchSnapshotObservation(false, capture, request.Grants, safeHits.Take(20).ToArray(), request.Generation);
        });
    }

    private async Task ApplyStatusAsync(SearchStatusKind status, SearchOperationError? error,
        WorkspaceOperationSession operationSession,
        CancellationToken cancellationToken, SearchScopeCapture? capture = null, int? generation = null)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(operationSession, cancellationToken) || generation is { } expected && expected != _filterGeneration) return;
            if (capture is not null && !_workspace.TryFilterCurrentHits(capture, Array.Empty<SearchHit>(), out _)) return;
            OperationError = error;
            SetStatus(new SearchStatusValue(status));
        });
    }

    private void ReportUnexpected(Exception _, WorkspaceOperationSession session, CancellationToken token)
    {
        _dispatcher.Post(() =>
        {
            if (!_operations.CanApply(session, token)) return;
            OperationError = SearchOperationError.Unexpected;
            SetStatus(new SearchStatusValue(SearchStatusKind.UnexpectedFailure));
        });
    }

    private void ClearStatus()
    {
        OperationError = null;
        SetStatus(default);
    }

    private void SetStatus(SearchStatusValue value)
    {
        if (_status == value) return;
        _status = value;
        this.RaisePropertyChanged(nameof(Status));
    }

    private static string FormatStatus(WorkspaceCopy copy, SearchStatusValue status) => status.Kind switch
    {
        SearchStatusKind.WorkspaceClosed => copy.WorkspaceClosed,
        SearchStatusKind.NoSourcesSelected => copy.SearchNoSourcesSelected,
        SearchStatusKind.Results => string.Format(copy.SearchResults, status.ResultCount),
        SearchStatusKind.ExpectedFailure or SearchStatusKind.UnexpectedFailure => copy.ScanFailed,
        _ => string.Empty
    };

    private void RaiseSearchLabels()
    {
        this.RaisePropertyChanged(nameof(SearchLabel));
        this.RaisePropertyChanged(nameof(SearchPlaceholder));
        this.RaisePropertyChanged(nameof(ResultsLabel));
        this.RaisePropertyChanged(nameof(SearchAllSourcesLabel));
        this.RaisePropertyChanged(nameof(SearchSelectedSourcesLabel));
        this.RaisePropertyChanged(nameof(SearchSourceFilterHeading));
        this.RaisePropertyChanged(nameof(Status));
        this.RaisePropertyChanged(nameof(SearchSnapshotNotice));
    }

    private void OnResultsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        InvalidateEmbedding();
        var previousHit = _selectedHit;
        if (args.Action == NotifyCollectionChangedAction.Add && args.NewItems is not null)
        {
            var contexts = GetSourceContexts();
            _updatingPresentedResults = true;
            try
            {
                var index = args.NewStartingIndex;
                foreach (SearchHit hit in args.NewItems)
                {
                    if (index < 0 || index > PresentedResults.Count) _presentedResults.Add(CreatePresentation(hit, contexts));
                    else _presentedResults.Insert(index++, CreatePresentation(hit, contexts));
                }
            }
            finally { _updatingPresentedResults = false; }
            return;
        }

        _updatingPresentedResults = true;
        try
        {
            var contexts = GetSourceContexts();
            _presentedResults.Clear();
            foreach (var hit in Results) _presentedResults.Add(CreatePresentation(hit, contexts));
        }
        finally { _updatingPresentedResults = false; }

        if (previousHit is not null)
            SelectedHit = Results.FirstOrDefault(hit => ReferenceEquals(hit, previousHit) || Equals(hit, previousHit));
        this.RaisePropertyChanged(nameof(SelectedResult));
    }

    private SearchResultPresentation CreatePresentation(SearchHit hit, IReadOnlyDictionary<string, string> contexts) =>
        new(hit, FormatSourceLabel(hit.SourceId, contexts));

    private IReadOnlyDictionary<string, string> GetSourceContexts() =>
        _sourceContexts ??= BuildSourceContexts();

    private void RefreshSourceLabels()
    {
        var contexts = GetSourceContexts();
        foreach (var result in PresentedResults)
            result.UpdateSourceLabel(FormatSourceLabel(result.Hit.SourceId, contexts));
        foreach (var option in _sourceOptions)
            option.Label = FormatSourceLabel(option.SourceId, contexts);
    }

    private string FormatSourceLabel(string sourceId, IReadOnlyDictionary<string, string> contexts) =>
        contexts.TryGetValue(sourceId, out var context)
            ? string.Format(_workspace.Copy.SearchResultSource, context)
            : string.Empty;

    private Dictionary<string, string> BuildSourceContexts()
    {
        var sources = _workspace.Sources.Where(source => source.IsEnabled)
            .DistinctBy(source => source.SourceId, StringComparer.Ordinal).ToArray();
        var paths = sources.Select(source => GetDisplaySegments(source.Root, _workspace.WorkspaceRoot)).ToArray();
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var index = 0; index < sources.Length; index++)
        {
            var segments = paths[index];
            for (var depth = 1; depth <= Math.Max(segments.Length, 1); depth++)
            {
                var candidate = JoinSuffix(segments, depth);
                if (paths.Where((_, other) => other != index)
                    .All(other => !string.Equals(candidate, JoinSuffix(other, depth), StringComparison.Ordinal)))
                {
                    labels[sources[index].SourceId] = candidate;
                    break;
                }
            }

            if (!labels.ContainsKey(sources[index].SourceId))
                labels[sources[index].SourceId] = JoinSuffix(segments, segments.Length);
        }

        foreach (var duplicate in labels.GroupBy(pair => pair.Value, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            var order = duplicate.Select(pair => pair.Key).OrderBy(sourceId => sourceId, StringComparer.Ordinal).ToArray();
            for (var index = 0; index < order.Length; index++)
                labels[order[index]] = $"{duplicate.Key} [{index + 1}]";
        }

        return labels;
    }

    private static string[] GetDisplaySegments(string sourceRoot, string? workspaceRoot)
    {
        try
        {
            var fullSourceRoot = Path.GetFullPath(sourceRoot);
            if (!string.IsNullOrWhiteSpace(workspaceRoot))
            {
                var relative = Path.GetRelativePath(Path.GetFullPath(workspaceRoot), fullSourceRoot);
                if (!Path.IsPathRooted(relative) && relative != "." && relative != ".." &&
                    !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                    !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
                    return SplitPath(relative);
            }

            var pathRoot = Path.GetPathRoot(fullSourceRoot) ?? string.Empty;
            var withoutRoot = fullSourceRoot[pathRoot.Length..];
            return SplitPath(withoutRoot);
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string[] SplitPath(string path) => path.Split(
        [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    private static string JoinSuffix(string[] segments, int depth) => segments.Length == 0
        ? string.Empty
        : string.Join("/", segments.TakeLast(Math.Min(depth, segments.Length)).Select(EscapeDisplaySegment));

    private static string EscapeDisplaySegment(string segment) => segment
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("[", "%5B", StringComparison.Ordinal)
        .Replace("]", "%5D", StringComparison.Ordinal);

    private SearchResultPresentation? FindPresentation(SearchHit? hit)
    {
        if (hit is null) return null;
        return PresentedResults.FirstOrDefault(item => ReferenceEquals(item.Hit, hit)) ??
            PresentedResults.FirstOrDefault(item => Equals(item.Hit, hit));
    }

    private string[] CurrentRequestedSourceIds() => (_isAllSources
            ? _workspace.Sources.Where(source => source.IsEnabled && !_workspace.IsSourceExcluded(source.SourceId))
                .Select(source => source.SourceId)
            : _sourceOptions.Where(option => option.IsSelected).Select(option => option.SourceId))
        .Distinct(StringComparer.Ordinal).ToArray();

    private bool IsWithinCurrentFilter(string sourceId) => _isAllSources || _sourceOptions.Any(option =>
        option.SourceId == sourceId && option.IsSelected);

    private void OnFilterChanged()
    {
        AdvanceFilterGeneration();
        ClearResultsAndSelection();
        OperationError = null;
        SetStatus(default);
    }

    private void AdvanceFilterGeneration()
    {
        var previous = _filterChanged;
        _filterChanged = new CancellationTokenSource();
        _filterGeneration++;
        previous.Cancel();
        previous.Dispose();
    }

    private void ClearResultsAndSelection()
    {
        StopSearchSnapshotObservation(hybrid: false, resetNotice: true);
        Results.Clear();
        if (_selectedHit is not null) SelectedHit = null;
    }

    private void RefreshSourceOptions(bool invalidateIfChanged = true)
    {
        var prior = _sourceOptions.ToDictionary(option => option.SourceId, option => option.IsSelected, StringComparer.Ordinal);
        var active = _workspace.Sources.Where(source => source.IsEnabled && !_workspace.IsSourceExcluded(source.SourceId))
            .DistinctBy(source => source.SourceId, StringComparer.Ordinal).ToArray();
        var contexts = GetSourceContexts();
        var nextLabels = active.ToDictionary(source => source.SourceId,
            source => FormatSourceLabel(source.SourceId, contexts), StringComparer.Ordinal);
        if (invalidateIfChanged && (_sourceOptions.Count != active.Length || _sourceOptions.Any(option =>
                !nextLabels.TryGetValue(option.SourceId, out var nextLabel) || !string.Equals(option.Label, nextLabel, StringComparison.Ordinal))))
        {
            AdvanceFilterGeneration();
            ClearResultsAndSelection();
            OperationError = null;
            SetStatus(default);
        }
        _sourceOptions.Clear();
        foreach (var source in active)
        {
            var option = new SearchSourceFilterOption(source.SourceId, nextLabels[source.SourceId], OnFilterChanged);
            option.SetSelectedWithoutNotification(prior.GetValueOrDefault(source.SourceId));
            _sourceOptions.Add(option);
        }
        this.RaisePropertyChanged(nameof(SourceOptions));
    }

}
