using System.Globalization;
using System.Reactive;
using System.Reactive.Linq;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class SearchViewModel
{
    private EmbedSelectedSearchHitWithCache? _embedding;
    private CancellationTokenSource? _embeddingChange;
    private string _embeddingModel = "", _embeddingRevision = "", _embeddingDimensions = "";
    private EmbedSelectedSearchHitDisposition? _embeddingStatus;
    private int _embeddingVectorCount;

    private void InitializeEmbedding(EmbedSelectedSearchHitWithCache? operation, IObservable<bool> idle)
    {
        _embedding = operation;
        EmbedSelectedCommand = ReactiveCommand.CreateFromTask(token =>
            _operations.RunAsync(EmbedSelectedAsync, token, (_, session, ct) =>
            {
                if (_operations.CanApply(session, ct)) SetEmbeddingStatus(EmbedSelectedSearchHitDisposition.Failed);
            }), idle);
    }

    /// <summary>Whether the composed desktop supports the explicit selected-hit operation.</summary>
    public bool HasEmbeddingHost => _embedding is not null;
    /// <summary>Explicitly entered local model ID; not discovered on startup.</summary>
    public string EmbeddingModel { get => _embeddingModel; set => ChangeProfile(ref _embeddingModel, value, nameof(EmbeddingModel)); }
    /// <summary>Caller-provided revision label; not a provider digest attestation.</summary>
    public string EmbeddingRevision { get => _embeddingRevision; set => ChangeProfile(ref _embeddingRevision, value, nameof(EmbeddingRevision)); }
    /// <summary>Expected full vector dimension, checked on return.</summary>
    public string EmbeddingDimensions { get => _embeddingDimensions; set => ChangeProfile(ref _embeddingDimensions, value, nameof(EmbeddingDimensions)); }
    /// <summary>Exact currently displayed hit identity, never document contents.</summary>
    public string EmbeddingSelectionDisplay => SelectedHit is { } hit ? $"{hit.RelativePath}\n{hit.SourceId}\n{hit.Revision}" : "";
    /// <summary>Only the explicit action may send the selected source to the local adapter.</summary>
    public ReactiveCommand<Unit, Unit> EmbedSelectedCommand { get; private set; } = null!;
    private bool German => _workspace.Language == UiLanguage.Deutsch;
    /// <summary>Localized opt-in heading.</summary>
    public string EmbeddingHeading => German ? "Lokale Embeddings (Ollama)" : "Local embeddings (Ollama)";
    /// <summary>Visible transfer boundary and limits.</summary>
    public string EmbeddingNotice => German
        ? "Nur der gewählte Treffer: Text wird bei Bedarf an 127.0.0.1:11434 gesendet. Modellrevision ist deine Kennung, kein geprüfter Digest. Erwartete volle Dimension angeben; Speicherung ist optional."
        : "Selected hit only: text is sent to 127.0.0.1:11434 when needed. Model revision is your label, not a verified digest. Enter the expected full dimension; caching is optional.";
    /// <summary>Model ID field label.</summary>
    public string EmbeddingModelLabel => German ? "Modell-ID" : "Model ID";
    /// <summary>Revision field label.</summary>
    public string EmbeddingRevisionLabel => German ? "Modellrevision (Kennung)" : "Model revision (label)";
    /// <summary>Dimension field label.</summary>
    public string EmbeddingDimensionsLabel => German ? "Erwartete Dimension" : "Expected dimensions";
    /// <summary>Explicit action label.</summary>
    public string EmbedSelectedLabel => German ? "Gewählten Treffer lokal einbetten" : "Embed selected hit locally";
    /// <summary>Safe localized outcome, never vector contents or provider exception text.</summary>
    public string EmbeddingStatus => _embeddingStatus switch
    {
        null => "",
        EmbedSelectedSearchHitDisposition.Embedded => German
            ? $"Geprüfte Vektoren: {_embeddingVectorCount}. Kein Nachweis der Speicherung."
            : $"Validated vectors: {_embeddingVectorCount}. Cache persistence not confirmed.",
        EmbedSelectedSearchHitDisposition.Cancelled => German ? "Abgebrochen." : "Cancelled.",
        EmbedSelectedSearchHitDisposition.Stale => German ? "Treffer veraltet. Erneut suchen." : "Stale hit. Search again.",
        _ => German ? "Kein Ergebnis: Auswahl, Freigabe und Modellprofil prüfen." : "No result: check selection, grant and model profile."
    };

    private void ChangeProfile(ref string field, string value, string property)
    {
        if (field == value) return;
        this.RaiseAndSetIfChanged(ref field, value, property);
        InvalidateEmbedding();
    }

    private void InvalidateEmbedding()
    {
        // Do not dispose another operation's token; its owner releases it on return.
        _embeddingChange?.Cancel();
        InvalidateHybrid();
        SetEmbeddingStatus(null);
        this.RaisePropertyChanged(nameof(EmbeddingSelectionDisplay));
    }

    private void SetEmbeddingStatus(EmbedSelectedSearchHitDisposition? status, int count = 0)
    {
        _embeddingStatus = status;
        _embeddingVectorCount = count;
        this.RaisePropertyChanged(nameof(EmbeddingStatus));
    }

    private void RaiseEmbeddingLabels()
    {
        foreach (var name in new[] { nameof(EmbeddingHeading), nameof(EmbeddingNotice), nameof(EmbeddingModelLabel),
            nameof(EmbeddingRevisionLabel), nameof(EmbeddingDimensionsLabel), nameof(EmbedSelectedLabel), nameof(EmbeddingStatus) })
            this.RaisePropertyChanged(name);
    }

    private async Task EmbedSelectedAsync(CancellationToken token, WorkspaceOperationSession session)
    {
        SetEmbeddingStatus(null);
        var hit = SelectedHit;
        var owner = _workspace.CaptureOwner();
        var model = EmbeddingModel;
        var revision = EmbeddingRevision;
        if (_embedding is null || hit is null || !Results.Any(value => ReferenceEquals(value, hit)) ||
            !IsSelected(hit) || owner.Session is null || owner.Resources is null || owner.Session.Id != hit.WorkspaceId ||
            !int.TryParse(EmbeddingDimensions, NumberStyles.None, CultureInfo.InvariantCulture, out var dimensions) ||
            !EmbeddingCacheKey.IsValidProfile(model, revision, dimensions))
        {
            SetEmbeddingStatus(EmbedSelectedSearchHitDisposition.Failed);
            return;
        }
        var grants = CaptureOpenScope().Where(g => g.SourceId == hit.SourceId).Take(2).ToArray();
        if (grants.Length != 1) { SetEmbeddingStatus(EmbedSelectedSearchHitDisposition.NotAuthorized); return; }
        var epoch = _workspace.SourceEpoch(hit.SourceId);
        using var changed = CancellationTokenSource.CreateLinkedTokenSource(token);
        _embeddingChange = changed;
        bool Current(bool allowCancelled = false) => _operations.CanApply(session, allowCancelled ? CancellationToken.None : changed.Token) &&
            model == EmbeddingModel && revision == EmbeddingRevision &&
            int.TryParse(EmbeddingDimensions, NumberStyles.None, CultureInfo.InvariantCulture, out var currentDimensions) && currentDimensions == dimensions &&
            ReferenceEquals(SelectedHit, hit) && IsSelected(hit) && Results.Any(value => ReferenceEquals(value, hit)) &&
            !owner.Resources.IsDisposed && owner.Resources is IWorkspaceRetirementState { IsRetired: false } &&
            _workspace.IsCurrent(owner.Session, owner.WorkspaceEpoch) &&
            _workspace.IsSourceProjectionCurrent(owner.Resources, owner.Session, hit.SourceId, epoch, requireVisible: true) &&
            CaptureOpenScope().Count(g => g == grants[0]) == 1;
        try
        {
            if (!Current()) return;
            var result = await _embedding.ExecuteAsync(owner.Session, owner.Resources, hit, grants, model, revision, dimensions, changed.Token);
            if (Current())
                SetEmbeddingStatus(result.Disposition, result.Segments.Count(s => s.Vector.Count > 0));
            else if (token.IsCancellationRequested && Current(allowCancelled: true))
                SetEmbeddingStatus(EmbedSelectedSearchHitDisposition.Cancelled);
        }
        catch (OperationCanceledException) when (changed.IsCancellationRequested)
        {
            if (token.IsCancellationRequested && Current(allowCancelled: true))
                SetEmbeddingStatus(EmbedSelectedSearchHitDisposition.Cancelled);
        }
        catch (Exception)
        {
            if (Current()) SetEmbeddingStatus(EmbedSelectedSearchHitDisposition.Failed);
        }
        finally
        {
            if (ReferenceEquals(_embeddingChange, changed)) _embeddingChange = null;
        }
    }
}
