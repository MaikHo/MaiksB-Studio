using System.Reactive;
using MaiksB.Studio.Core.Search;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>One mapped, run-offered reference with a visible exact identity.</summary>
public sealed record ContextReferenceChoice(string Display, RetrievalProvenance Provenance);

public sealed partial class LocalChatPanelViewModel
{
    private enum EvidenceReviewKind { Gap, Contradiction }
    private EvidenceReviewKind? _evidenceReviewKind;
    private SelectedHitChatHost? _contextHost;
    private SelectedHitChatSelection? _selectedContext;
    private string _referenceText = string.Empty;
    private bool _missingEvidence;
    private IReadOnlyList<ContextReferenceChoice> _contextReferenceChoices = [];
    private ContextReferenceChoice? _selectedContextReference;

    internal void BindSelectedHitHost(SelectedHitChatHost host)
    {
        EnsureUiThread();
        _contextHost = host;
        ClearSelectedContext();
        NotifyContext();
    }

    /// <summary>Only the composed desktop exposes a source-context action.</summary>
    public bool HasContextHost => _contextHost is not null;
    /// <summary>Explicitly captures the current search selection without sending data.</summary>
    public ReactiveCommand<Unit, Unit> SelectContextCommand { get; }
    /// <summary>Adds the currently selected hit to the displayed bounded context.</summary>
    public ReactiveCommand<Unit, Unit> AddContextCommand { get; }
    /// <summary>Clears the complete selection and any earlier transient answer.</summary>
    public ReactiveCommand<Unit, Unit> ClearContextCommand { get; }
    /// <summary>Explicitly sends only the displayed hit and question to the selected loopback model.</summary>
    public ReactiveCommand<Unit, Unit> SendWithContextCommand { get; }
    /// <summary>Prepares a question only; no source is read or sent.</summary>
    public ReactiveCommand<Unit, Unit> PrepareGapReviewCommand { get; }
    /// <summary>Prepares a cross-document comparison question only.</summary>
    public ReactiveCommand<Unit, Unit> PrepareContradictionReviewCommand { get; }
    /// <summary>Explicitly selected references, not document contents.</summary>
    public int ContextSelectionCount => _selectedContext?.Items.Count ?? 0;
    /// <summary>A prepared review cannot be sent by the context-free chat command.</summary>
    public bool IsEvidenceReviewPrepared => _evidenceReviewKind is not null;
    /// <summary>Only a contradiction review requires more than one explicit source.</summary>
    public bool HasRequiredReviewSources => _evidenceReviewKind switch
    {
        EvidenceReviewKind.Gap => ContextSelectionCount >= 1,
        EvidenceReviewKind.Contradiction => ContextSelectionCount >= 2,
        _ => true
    };
    /// <summary>Localized question preparation action for possible gaps.</summary>
    public string PrepareGapReviewLabel => Text("PrepareGapReview");
    /// <summary>Localized question preparation action for possible contradictions.</summary>
    public string PrepareContradictionReviewLabel => Text("PrepareContradictionReview");
    /// <summary>Explains the explicit context and question preparation boundaries.</summary>
    public string EvidenceReviewNotice => Text("EvidenceReviewNotice");
    /// <summary>Explains how to send or leave the active review mode.</summary>
    public string EvidenceReviewPreparedNotice => Text("EvidenceReviewPreparedNotice");

    private void PrepareEvidenceReview(EvidenceReviewKind kind)
    {
        EnsureUiThread();
        if (!IsEnabled || IsBusy || IsDisposed || IsStorageOperationPending || _useExplicitLanProfile ||
            !string.IsNullOrWhiteSpace(Prompt) || _selectedContext is not { } selection ||
            _contextHost?.IsCurrent(selection) != true ||
            selection.Items.Count < (kind == EvidenceReviewKind.Contradiction ? 2 : 1)) return;
        // Only a generic, editable question is prepared. Actual read/transfer still requires SendWithContext.
        SetEvidenceReviewKind(kind);
        Prompt = Text(kind == EvidenceReviewKind.Gap ? "GapReviewQuestion" : "ContradictionReviewQuestion");
        ClearContextResult();
        Response = string.Empty;
        SetStatus("ReviewPrepared");
    }

    private void SetEvidenceReviewKind(EvidenceReviewKind? kind)
    {
        if (_evidenceReviewKind == kind) return;
        _evidenceReviewKind = kind;
        this.RaisePropertyChanged(nameof(IsEvidenceReviewPrepared));
        this.RaisePropertyChanged(nameof(HasRequiredReviewSources));
    }

    /// <summary>Exact immutable selection displayed before the explicit send.</summary>
    public bool HasSelectedContext => _selectedContext is not null;
    /// <summary>Identity only: relative path, source ID and exact revision.</summary>
    public string SelectedContextDisplay => _selectedContext is { } selection
        ? string.Join("\n\n", selection.Items.Select(i => $"{i.Hit.RelativePath}\n{i.Hit.SourceId}\n{i.Hit.Revision}"))
        : string.Empty;
    /// <summary>Only Core-mapped identities, never model-provided paths or links.</summary>
    public string ContextReferences => _missingEvidence
        ? string.Join("\n", new[] { _referenceText, Text("MissingContextEvidence") }.Where(s => s.Length > 0))
        : _referenceText;
    /// <summary>Whether the transient reference display has content.</summary>
    public bool HasContextReferences => _referenceText.Length != 0 || _missingEvidence;
    /// <summary>Whether the answer mapped the selected source to an offered reference.</summary>
    public bool HasMappedContextReference => SelectedContextReference is not null;
    /// <summary>Only exact reference identities mapped by the Core in the last successful run.</summary>
    public IReadOnlyList<ContextReferenceChoice> ContextReferenceChoices => _contextReferenceChoices;
    /// <summary>Whether the answer has choices to show.</summary>
    public bool HasContextReferenceChoices => _contextReferenceChoices.Count != 0;
    /// <summary>Explicitly selected mapped reference; a foreign object cannot be selected.</summary>
    public ContextReferenceChoice? SelectedContextReference
    {
        get => _selectedContextReference;
        set
        {
            var selected = value is not null && _contextReferenceChoices.Any(c => ReferenceEquals(c, value)) ? value : null;
            this.RaiseAndSetIfChanged(ref _selectedContextReference, selected);
            this.RaisePropertyChanged(nameof(HasMappedContextReference));
        }
    }
    /// <summary>Revalidates and opens the mapped selected hit using the existing document path.</summary>
    public ReactiveCommand<Unit, Unit> OpenContextReferenceCommand { get; }
    /// <summary>Localized action; opening the document clears the transient chat.</summary>
    public string OpenContextReferenceLabel => Text("OpenContextReference");
    /// <summary>Localized selection action.</summary>
    public string SelectContextLabel => Text("SelectContext");
    /// <summary>Localized append action.</summary>
    public string AddContextLabel => Text("AddContext");
    /// <summary>Localized clear action.</summary>
    public string ClearContextLabel => Text("ClearContext");
    /// <summary>Localized mapped reference selector label.</summary>
    public string ChooseContextReferenceLabel => Text("ChooseContextReference");
    /// <summary>Localized explicit context-send action.</summary>
    public string SendContextLabel => Text("SendContext");
    /// <summary>Localized transfer and persistence boundary.</summary>
    public string ContextNotice => Text("ContextNotice");
    /// <summary>Localized warning for mapped references.</summary>
    public string ContextReferencesLabel => Text("ContextReferences");

    private void SelectContext(bool append)
    {
        EnsureUiThread();
        if (!IsEnabled || IsBusy || IsDisposed || IsStorageOperationPending) return;
        var captured = _contextHost?.Capture(append ? _selectedContext : null);
        if (captured is null)
        {
            if (!append) ClearSelectedContext();
            SetStatus("ContextRejected");
            return;
        }
        ClearSelectedContext();
        _selectedContext = captured;
        NotifyContext();
        SetStatus("Ready");
    }

    private void ClearContextFromUser()
    {
        EnsureUiThread();
        if (!IsEnabled || IsBusy || IsDisposed || IsStorageOperationPending) return;
        ClearSelectedContext();
        SetStatus("Ready");
    }

    private void ClearSelectedContext()
    {
        _selectedContext = null;
        if (HasContextReferences) Response = string.Empty;
        ClearContextResult();
        NotifyContext();
    }

    private void ClearContextResult()
    {
        _referenceText = string.Empty;
        _missingEvidence = false;
        _contextReferenceChoices = [];
        SelectedContextReference = null;
        this.RaisePropertyChanged(nameof(ContextReferenceChoices));
        this.RaisePropertyChanged(nameof(HasContextReferenceChoices));
        this.RaisePropertyChanged(nameof(ContextReferences));
        this.RaisePropertyChanged(nameof(HasContextReferences));
    }

    private void NotifyContext()
    {
        this.RaisePropertyChanged(nameof(HasContextHost));
        this.RaisePropertyChanged(nameof(HasSelectedContext));
        this.RaisePropertyChanged(nameof(ContextSelectionCount));
        this.RaisePropertyChanged(nameof(HasRequiredReviewSources));
        this.RaisePropertyChanged(nameof(PrepareGapReviewLabel));
        this.RaisePropertyChanged(nameof(PrepareContradictionReviewLabel));
        this.RaisePropertyChanged(nameof(EvidenceReviewNotice));
        this.RaisePropertyChanged(nameof(EvidenceReviewPreparedNotice));
        this.RaisePropertyChanged(nameof(SelectedContextDisplay));
        this.RaisePropertyChanged(nameof(SelectContextLabel));
        this.RaisePropertyChanged(nameof(AddContextLabel));
        this.RaisePropertyChanged(nameof(ClearContextLabel));
        this.RaisePropertyChanged(nameof(ChooseContextReferenceLabel));
        this.RaisePropertyChanged(nameof(SendContextLabel));
        this.RaisePropertyChanged(nameof(ContextNotice));
        this.RaisePropertyChanged(nameof(ContextReferencesLabel));
        this.RaisePropertyChanged(nameof(OpenContextReferenceLabel));
        this.RaisePropertyChanged(nameof(ContextReferences));
    }

    private async Task SendWithContextAsync()
    {
        var operation = await TryStartOperationAsync(OperationKind.SendWithContext).ConfigureAwait(false);
        if (operation is null) return;
        var terminal = "ContextRejected";
        try
        {
            bool Current() => IsCurrent(operation) && IsContextSendCurrent(operation);
            var result = await _contextHost!.SendAsync(operation.Selection!, operation.Request, operation.ProviderId,
                operation.ModelId!, operation.Prompt!, Current, operation.Cancellation.Token).ConfigureAwait(false);
            if (result?.Status == SelectedAnswerStatus.Ready)
            {
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!Current() || _contextHost.IsCurrent(operation.Selection!) != true) return;
                    Response = result.AnswerText ?? string.Empty;
                    // Unknown keys are not displayed or interpreted as paths.
                    _referenceText = string.Join("\n", result.References.Select(r =>
                        $"{r.Provenance.RelativePath}\n{r.Provenance.SourceId}\n{r.Provenance.Revision}"));
                    _missingEvidence = result.HasMissingEvidence;
                    _contextReferenceChoices = Array.AsReadOnly(result.References.Select(r =>
                        new ContextReferenceChoice($"{r.Provenance.RelativePath} | {r.Provenance.SourceId} | {r.Provenance.Revision}", r.Provenance)).ToArray());
                    this.RaisePropertyChanged(nameof(ContextReferenceChoices));
                    this.RaisePropertyChanged(nameof(HasContextReferenceChoices));
                    SelectedContextReference = _contextReferenceChoices.Count == 1 ? _contextReferenceChoices[0] : null;
                    this.RaisePropertyChanged(nameof(ContextReferences));
                    this.RaisePropertyChanged(nameof(HasContextReferences));
                    terminal = operation.ReviewKind is null ? "ContextCompleted" : "ReviewCompleted";
                }).ConfigureAwait(false);
            }
            else if (result?.Status == SelectedAnswerStatus.ModelFailed) terminal = "Failed";
            else if (result?.Status == SelectedAnswerStatus.Cancelled) terminal = "Cancelled";
            else if (result?.Status == SelectedAnswerStatus.InvalidModelResponse) terminal = "ContextInvalidResponse";
        }
        catch (OperationCanceledException) when (operation.Cancellation.IsCancellationRequested) { terminal = "Cancelled"; }
        catch (Exception) { terminal = "Failed"; }
        finally { await FinishOperationAsync(operation, terminal).ConfigureAwait(false); }
    }
    private bool IsContextSendCurrent(Operation operation) => !_useExplicitLanProfile &&
        ReferenceEquals(operation.Selection, _selectedContext) && operation.ReviewKind == _evidenceReviewKind &&
        HasRequiredReviewSources && ModelId == operation.ModelId &&
        Prompt == operation.Prompt && SelectedProviderId == operation.ProviderId &&
        operation.Selection is { } selection && _contextHost?.IsCurrent(selection) == true;

    private async Task OpenContextReferenceAsync()
    {
        var operation = await TryStartOperationAsync(OperationKind.OpenReference).ConfigureAwait(false);
        if (operation is null) return;
        var opened = false;
        try
        {
            if (operation.Reference is null) return;
            opened = await _contextHost!.OpenReferenceAsync(operation.Selection!, operation.Reference, operation.Cancellation.Token).ConfigureAwait(false);
            if (opened)
                await _dispatcher.InvokeAsync(() =>
                {
                    if (IsCurrent(operation) && _contextHost.IsCurrent(operation.Selection!)) ClosePanel();
                    else opened = false;
                }).ConfigureAwait(false);
        }
        catch (Exception) { opened = false; }
        finally { await FinishOperationAsync(operation, opened ? "Ready" : "ContextRejected").ConfigureAwait(false); }
    }
}
