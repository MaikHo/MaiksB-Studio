using System.Globalization;
using System.Reactive;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SearchViewModel
{
    private SearchWithLocalQueryEmbedding? _hybrid;
    private CancellationTokenSource? _hybridChange;
    private CancellationTokenSource? _hybridOpenChange;
    private CachedHybridSearchResult? _hybridResult;
    private bool _hybridCancelled;
    private Func<bool>? _hybridScopeCurrent;
    private Func<SearchHit, CancellationToken, Func<bool>, Task<bool>>? _openHybrid;
    private long _hybridSelectionGeneration;
    private HybridResultPresentation? _selectedHybridResult;
    private IReadOnlyList<HybridResultPresentation> _hybridRows = [];
    private bool? _hybridOpenSucceeded;

    internal void BindHybridOpen(Func<SearchHit, CancellationToken, Func<bool>, Task<bool>> open) =>
        _openHybrid = open ?? throw new ArgumentNullException(nameof(open));

    private void InitializeHybrid(SearchWithLocalQueryEmbedding? hybrid, IObservable<bool> idle)
    {
        _hybrid = hybrid;
        HybridSearchCommand = ReactiveCommand.CreateFromTask(token =>
            _operations.RunAsync(HybridSearchAsync, token, (_, operation, ct) =>
            {
                if (_operations.CanApply(operation, ct))
                    SetHybridResult(new(CachedHybridSearchDisposition.Unavailable, null, false, []));
            }), idle);
        OpenHybridResultCommand = ReactiveCommand.CreateFromTask(token =>
            _operations.RunAsync(OpenHybridResultAsync, token, (_, operation, ct) =>
            {
                if (_operations.CanApply(operation, ct)) SetHybridOpenStatus(false);
            }), idle.CombineLatest(this.WhenAnyValue(vm => vm.SelectedHybridResult),
                (isIdle, selected) => isIdle && selected is not null));
    }

    /// <summary>Explicit query-only transfer to the configured local embedding host.</summary>
    public ReactiveCommand<Unit, Unit> HybridSearchCommand { get; private set; } = null!;
    /// <summary>Whether the query embedding use case is composed.</summary>
    public bool HasHybridHost => _hybrid is not null;
    /// <summary>Action text for local hybrid search.</summary>
    public string HybridSearchLabel => German ? "Suchanfrage lokal einbetten und hybrid suchen" : "Embed query locally and search hybrid";
    /// <summary>Explicit query transfer boundary and independent baseline.</summary>
    public string HybridNotice => German
        ? "Nur die eingegebene Suchanfrage wird an 127.0.0.1:11434 gesendet. Keine Dokumentübertragung; nur vorhandene Vektoren des angegebenen Profils. Die Volltextliste bleibt unabhängig."
        : "Only the entered query is sent to 127.0.0.1:11434. No document transfer; only existing vectors for the specified profile. The full-text list remains independent.";
    /// <summary>Safe localized outcome, distinguishing fallback and bounded cache scope.</summary>
    public string HybridStatus => _hybridCancelled ? (German ? "Abgebrochen." : "Cancelled.") :
        _hybridResult is null ? "" : _hybridResult.Disposition != CachedHybridSearchDisposition.Succeeded
        ? (German ? "Keine aktuelle Rangliste verfügbar." : "No current ranking available.")
        : (German ? (_hybridResult.UsedSemanticCache ? "Hybride Rangliste" : "Nur Volltext") : (_hybridResult.UsedSemanticCache ? "Hybrid ranking" : "Full text only"))
          + $": {_hybridResult.Hits.Count}. " +
          (_hybridResult.CacheRanking is { } cache
              ? (German ? $"Cache-Kandidaten: {cache.CachedCandidates}; verworfen: {cache.RejectedCandidates}. " :
                  $"Cache candidates: {cache.CachedCandidates}; rejected: {cache.RejectedCandidates}. ") : "") +
          (German ? "Keine Aussage zur Gesamtabdeckung." : "No statement about corpus coverage.");
    /// <summary>Separate bounded display with exact identity and rank provenance; not opening authority.</summary>
    public IReadOnlyList<HybridResultPresentation> HybridRows => _hybridRows;
    /// <summary>Explicit selection in the hybrid list, independent of the FTS selection.</summary>
    public HybridResultPresentation? SelectedHybridResult
    {
        get => _selectedHybridResult;
        set
        {
            var current = _hybridRows.FirstOrDefault(row => ReferenceEquals(row, value));
            if (ReferenceEquals(current, _selectedHybridResult)) return;
            _hybridSelectionGeneration++;
            _hybridOpenChange?.Cancel();
            this.RaiseAndSetIfChanged(ref _selectedHybridResult, current);
            SetHybridOpenStatus(null);
        }
    }
    /// <summary>Revalidates and opens the selected hybrid hit without replacing the FTS results.</summary>
    public ReactiveCommand<Unit, Unit> OpenHybridResultCommand { get; private set; } = null!;
    /// <summary>Localized deliberate open action.</summary>
    public string OpenHybridResultLabel => German ? "Hybride Fundstelle öffnen" : "Open hybrid result";
    /// <summary>Safe localized outcome, distinguishing a stale or unavailable hit from success.</summary>
    public string HybridOpenStatus => _hybridOpenSucceeded switch
    {
        true => German ? "Fundstelle geöffnet." : "Result opened.",
        false => German ? "Fundstelle nicht geöffnet. Erneut suchen und auswählen." : "Result not opened. Search again and select it.",
        _ => ""
    };

    private string FormatHybridRow(HybridSearchHit h) =>
        $"{h.Hit.RelativePath}\n{h.Hit.SourceId} | {h.Hit.Revision}\n" +
        (h.Evidence switch
        {
            SearchEvidenceSource.FullText => German ? "Volltext" : "Full text",
            SearchEvidenceSource.Semantic => German ? "Semantisch (Cache)" : "Semantic (cache)",
            _ => German ? "Volltext + semantisch" : "Full text + semantic"
        }) + $" | RRF {h.ReciprocalRankScore.ToString("F6", CultureInfo.InvariantCulture)}";

    private void SetHybridOpenStatus(bool? succeeded)
    {
        _hybridOpenSucceeded = succeeded;
        this.RaisePropertyChanged(nameof(HybridOpenStatus));
    }
    private void RefreshHybridRows()
    {
        _hybridRows = _hybridResult?.Hits.Select(h => new HybridResultPresentation(h, FormatHybridRow(h))).ToArray() ?? [];
        SelectedHybridResult = null;
        SetHybridOpenStatus(null);
        this.RaisePropertyChanged(nameof(HybridRows));
    }
    private void RaiseHybridLabels()
    {
        this.RaisePropertyChanged(nameof(HybridSearchLabel));
        this.RaisePropertyChanged(nameof(HybridNotice));
        this.RaisePropertyChanged(nameof(HybridStatus));
        this.RaisePropertyChanged(nameof(HybridSnapshotNotice));
        this.RaisePropertyChanged(nameof(OpenHybridResultLabel));
        this.RaisePropertyChanged(nameof(HybridOpenStatus));
        RefreshHybridRows();
    }
    private void SetHybridResult(CachedHybridSearchResult? result, bool cancelled = false, Func<bool>? scopeCurrent = null)
    {
        StopSearchSnapshotObservation(hybrid: true, resetNotice: true);
        _hybridResult = result;
        _hybridScopeCurrent = scopeCurrent;
        _hybridCancelled = cancelled || result?.Disposition == CachedHybridSearchDisposition.Cancelled;
        this.RaisePropertyChanged(nameof(HybridStatus));
        RefreshHybridRows();
    }

    private async Task OpenHybridResultAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        SetHybridOpenStatus(null);
        var selected = SelectedHybridResult;
        var scope = _hybridScopeCurrent;
        var generation = _hybridSelectionGeneration;
        using var changed = CancellationTokenSource.CreateLinkedTokenSource(token);
        _hybridOpenChange = changed;
        bool IsCurrent() => _operations.CanApply(operation, changed.Token) && generation == _hybridSelectionGeneration &&
            ReferenceEquals(selected, SelectedHybridResult) && _hybridRows.Any(row => ReferenceEquals(row, selected)) &&
            ReferenceEquals(scope, _hybridScopeCurrent) && scope?.Invoke() == true;
        try
        {
            if (selected is null || _openHybrid is null || !IsCurrent()) return;
            var opened = await _openHybrid(selected.Result.Hit, changed.Token, IsCurrent);
            if (IsCurrent()) SetHybridOpenStatus(opened);
        }
        catch (OperationCanceledException) when (changed.IsCancellationRequested) { }
        catch (Exception)
        {
            if (IsCurrent()) SetHybridOpenStatus(false);
        }
        finally
        {
            if (ReferenceEquals(_hybridOpenChange, changed)) _hybridOpenChange = null;
        }
    }

    private void InvalidateHybrid()
    {
        _hybridChange?.Cancel();
        SetHybridResult(null);
    }

    private async Task HybridSearchAsync(CancellationToken token, WorkspaceOperationSession operation)
    {
        SetHybridResult(null);
        var owner = _workspace.CaptureOwner();
        var capture = _workspace.CaptureSearchScope(CurrentRequestedSourceIds());
        var grants = CaptureOpenScope();
        var query = SearchQuery;
        var model = EmbeddingModel;
        var revision = EmbeddingRevision;
        var generation = _filterGeneration;
        if (_hybrid is null || owner.Session is null || owner.Resources is null || capture is null ||
            !int.TryParse(EmbeddingDimensions, NumberStyles.None, CultureInfo.InvariantCulture, out var dimensions) ||
            !EmbeddingCacheKey.IsValidProfile(model, revision, dimensions) || grants.Length == 0)
        {
            SetHybridResult(new(CachedHybridSearchDisposition.Unavailable, null, false, []));
            return;
        }
        using var changed = CancellationTokenSource.CreateLinkedTokenSource(token, _filterChanged.Token);
        _hybridChange = changed;
        bool ScopeCurrent() => _operations.IsActive && generation == _filterGeneration && query == SearchQuery && model == EmbeddingModel && revision == EmbeddingRevision &&
            int.TryParse(EmbeddingDimensions, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d == dimensions &&
            !owner.Resources.IsDisposed && owner.Resources is IWorkspaceRetirementState { IsRetired: false } &&
            _workspace.IsCurrent(owner.Session, owner.WorkspaceEpoch) &&
            grants.All(g => _workspace.IsSourceProjectionCurrent(owner.Resources, owner.Session, g.SourceId,
                capture.SourceEpochs.GetValueOrDefault(g.SourceId, -1), requireVisible: true)) &&
            grants.ToHashSet().SetEquals(CaptureOpenScope());
        bool Current(bool allowCancelled = false) => _operations.CanApply(operation, allowCancelled ? CancellationToken.None : changed.Token) && ScopeCurrent();
        try
        {
            if (!Current()) return;
            var result = await _hybrid.ExecuteAsync(owner.Session, owner.Resources, query, grants, model, revision, dimensions, 20, changed.Token);
            if (Current() && _workspace.TryFilterCurrentHits(capture, result.Hits.Select(h => h.Hit).ToArray(), out var safe)
                && safe.Length == result.Hits.Count)
            {
                SetHybridResult(result, scopeCurrent: ScopeCurrent);
                if (result.Disposition == CachedHybridSearchDisposition.Succeeded)
                    StartSearchSnapshotObservation(true, capture, grants, safe, generation);
            }
            else if (token.IsCancellationRequested && Current(allowCancelled: true))
                SetHybridResult(null, cancelled: true);
        }
        catch (OperationCanceledException) when (changed.IsCancellationRequested)
        {
            if (token.IsCancellationRequested && Current(allowCancelled: true)) SetHybridResult(null, cancelled: true);
        }
        finally
        {
            if (ReferenceEquals(_hybridChange, changed)) _hybridChange = null;
        }
    }
}

/// <summary>Presentation-only identity-bearing row; reopening still goes through the authorized Core path.</summary>
public sealed class HybridResultPresentation
{
    internal HybridResultPresentation(HybridSearchHit result, string display) => (Result, Display) = (result, display);
    internal HybridSearchHit Result { get; }
    /// <summary>Localized path, identity, revision and ranking provenance.</summary>
    public string Display { get; }
}
