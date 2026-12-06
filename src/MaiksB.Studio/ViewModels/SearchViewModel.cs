using System.Collections.ObjectModel;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Localization;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Runtime.ExceptionServices;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the local search query, revision-bound results, selection, and their UI-thread handoff.</summary>
public sealed class SearchViewModel : ReactiveObject, IActivatableViewModel
{
    private enum SearchStatusKind { Empty, WorkspaceClosed, Results, ExpectedFailure, UnexpectedFailure }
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
    private string _searchQuery = string.Empty;
    private SearchHit? _selectedHit;
    private SearchStatusValue _status;
    private SearchOperationError? _operationError;

    internal SearchViewModel(SearchDocuments searchDocuments, WorkspacePresentationContext workspace,
        WorkspaceOperationLifecycle operations, IUiDispatcher dispatcher)
    {
        _searchDocuments = searchDocuments ?? throw new ArgumentNullException(nameof(searchDocuments));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        SearchCommand = ReactiveCommand.CreateFromTask(token =>
            _operations.RunAsync((ct, session) => SearchAsync(ct, session), token, ReportUnexpected, ClearStatus), idle);

        this.WhenActivated(disposables =>
        {
            _workspace.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ => RaiseSearchLabels())
                .DisposeWith(disposables);
        });
    }

    /// <summary>Owns subscriptions needed while the modular search view is active.</summary>
    public ViewModelActivator Activator { get; } = new();

    /// <summary>The bounded literal query for the current workspace.</summary>
    public string SearchQuery { get => _searchQuery; set => this.RaiseAndSetIfChanged(ref _searchQuery, value); }

    /// <summary>The bounded, revision-bound results of the last completed search.</summary>
    public ObservableCollection<SearchHit> Results { get; } = new();

    /// <summary>The currently selected hit, passed explicitly to the shell's document-opening boundary.</summary>
    public SearchHit? SelectedHit { get => _selectedHit; set => this.RaiseAndSetIfChanged(ref _selectedHit, value); }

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
        var selectedChanged = _selectedHit is not null;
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
        if (selectedChanged) Publish(() => this.RaisePropertyChanged(nameof(SelectedHit)));
        if (statusChanged) Publish(() => this.RaisePropertyChanged(nameof(Status)));
        if (errorChanged) Publish(() => this.RaisePropertyChanged(nameof(OperationError)));
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Search workspace reset observers failed.", failures);
    }

    internal bool IsSelected(SearchHit hit) => Equals(SelectedHit, hit);

    internal void RemoveSource(string sourceId)
    {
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
        }
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Search source reset observers failed.", failures);
    }

    private async Task SearchAsync(CancellationToken cancellationToken, WorkspaceOperationSession operationSession)
    {
        var capture = await _dispatcher.InvokeAsync(_workspace.CaptureSearchScope);
        if (capture is null)
        {
            await ApplyStatusAsync(SearchStatusKind.WorkspaceClosed, null, operationSession, cancellationToken);
            return;
        }

        var query = await _dispatcher.InvokeAsync(() => SearchQuery);
        SearchOutcome outcome;
        try
        {
            outcome = await _searchDocuments.ExecuteAsync(capture.Session, capture.Session.Id, query, 20,
                capture.AllowedSourceIds, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
        catch
        {
            await ApplyStatusAsync(SearchStatusKind.UnexpectedFailure, SearchOperationError.Unexpected,
                operationSession, cancellationToken, capture);
            return;
        }

        if (cancellationToken.IsCancellationRequested) return;
        switch (outcome)
        {
            case SearchCancelled:
                return;
            case SearchFailed:
                await ApplyStatusAsync(SearchStatusKind.ExpectedFailure, SearchOperationError.Expected,
                    operationSession, cancellationToken, capture);
                return;
            case SearchSucceeded:
                break;
            default:
                await ApplyStatusAsync(SearchStatusKind.UnexpectedFailure, SearchOperationError.Unexpected,
                    operationSession, cancellationToken, capture);
                return;
        }

        var hits = ((SearchSucceeded)outcome).Hits;
        cancellationToken.ThrowIfCancellationRequested();
        await _dispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(operationSession, cancellationToken) ||
                !_workspace.TryFilterCurrentHits(capture, hits, out var safeHits)) return;
            Results.Clear();
            foreach (var hit in safeHits.Take(20)) Results.Add(hit);
            if (SelectedHit is not null && !Results.Contains(SelectedHit)) SelectedHit = null;
            SetStatus(new SearchStatusValue(SearchStatusKind.Results, Results.Count));
        });
    }

    private async Task ApplyStatusAsync(SearchStatusKind status, SearchOperationError? error,
        WorkspaceOperationSession operationSession,
        CancellationToken cancellationToken, SearchScopeCapture? capture = null)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(operationSession, cancellationToken)) return;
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
        SearchStatusKind.Results => string.Format(copy.SearchResults, status.ResultCount),
        SearchStatusKind.ExpectedFailure or SearchStatusKind.UnexpectedFailure => copy.ScanFailed,
        _ => string.Empty
    };

    private void RaiseSearchLabels()
    {
        this.RaisePropertyChanged(nameof(SearchLabel));
        this.RaisePropertyChanged(nameof(SearchPlaceholder));
        this.RaisePropertyChanged(nameof(ResultsLabel));
        this.RaisePropertyChanged(nameof(Status));
    }
}
