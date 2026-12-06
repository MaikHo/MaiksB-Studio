using System.Collections.ObjectModel;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Localization;
using ReactiveUI;
using System.Reactive.Disposables;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns the local search query, revision-bound results, selection, and their UI-thread handoff.</summary>
public sealed class SearchViewModel : ReactiveObject, IActivatableViewModel
{
    private readonly SearchDocuments _searchDocuments;
    private readonly WorkspacePresentationContext _workspace;
    private readonly WorkspaceOperationLifecycle _operations;
    private readonly IUiDispatcher _dispatcher;
    private string _searchQuery = string.Empty;
    private SearchHit? _selectedHit;
    private string _status = string.Empty;

    internal SearchViewModel(SearchDocuments searchDocuments, WorkspacePresentationContext workspace,
        WorkspaceOperationLifecycle operations, IUiDispatcher dispatcher)
    {
        _searchDocuments = searchDocuments ?? throw new ArgumentNullException(nameof(searchDocuments));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        var idle = _operations.WhenAnyValue(owner => owner.IsBusy).Select(busy => !busy);
        SearchCommand = ReactiveCommand.CreateFromTask(token =>
            _operations.RunAsync((ct, session) => SearchAsync(ct, session), token, ReportUnexpected), idle);

        this.WhenActivated(disposables =>
        {
            _workspace.WhenAnyValue(owner => owner.Language)
                .Subscribe(_ => RaiseSearchLabels())
                .DisposeWith(disposables);
            SearchCommand.ThrownExceptions
                .Subscribe(_ => SetStatus(_workspace.Copy.ScanFailed))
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
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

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
        Results.Clear();
        SelectedHit = null;
        Status = string.Empty;
    }

    internal bool IsSelected(SearchHit hit) => Equals(SelectedHit, hit);

    internal void RemoveSource(string sourceId)
    {
        for (var index = Results.Count - 1; index >= 0; index--)
            if (Results[index].SourceId == sourceId) Results.RemoveAt(index);
        if (SelectedHit?.SourceId == sourceId) SelectedHit = null;
    }

    private async Task SearchAsync(CancellationToken cancellationToken, WorkspaceOperationSession operationSession)
    {
        var capture = await _dispatcher.InvokeAsync(_workspace.CaptureSearchScope);
        if (capture is null)
        {
            await ApplyStatusAsync(_workspace.Copy.WorkspaceClosed, operationSession, cancellationToken);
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
            await ApplyStatusAsync(_workspace.Copy.ScanFailed, operationSession, cancellationToken, capture);
            return;
        }

        if (outcome is SearchCancelled || cancellationToken.IsCancellationRequested) return;
        if (outcome is SearchFailed)
        {
            await ApplyStatusAsync(_workspace.Copy.ScanFailed, operationSession, cancellationToken, capture);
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
            Status = string.Format(_workspace.Copy.SearchResults, Results.Count);
        });
    }

    private async Task ApplyStatusAsync(string message, WorkspaceOperationSession operationSession,
        CancellationToken cancellationToken, SearchScopeCapture? capture = null)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (!_operations.CanApply(operationSession, cancellationToken)) return;
            if (capture is not null && !_workspace.TryFilterCurrentHits(capture, Array.Empty<SearchHit>(), out _)) return;
            Status = message;
        });
    }

    private void ReportUnexpected(Exception _, WorkspaceOperationSession session, CancellationToken token)
    {
        _dispatcher.Post(() =>
        {
            if (_operations.CanApply(session, token)) Status = _workspace.Copy.ScanFailed;
        });
    }

    private void SetStatus(string status)
    {
        if (_dispatcher.CheckAccess()) Status = status;
        else _dispatcher.Post(() => Status = status);
    }

    private void RaiseSearchLabels()
    {
        this.RaisePropertyChanged(nameof(SearchLabel));
        this.RaisePropertyChanged(nameof(SearchPlaceholder));
        this.RaisePropertyChanged(nameof(ResultsLabel));
    }
}
