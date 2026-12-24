using System.Reactive;
using MaiksB.Studio.Core.Search;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

public sealed partial class LocalChatPanelViewModel
{
    private SelectedHitChatHost? _contextHost;
    private SelectedHitChatSelection? _selectedContext;
    private string _referenceText = string.Empty;
    private bool _missingEvidence;
    private bool _mapped;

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
    /// <summary>Explicitly sends only the displayed hit and question to the selected loopback model.</summary>
    public ReactiveCommand<Unit, Unit> SendWithContextCommand { get; }
    /// <summary>Exact immutable selection displayed before the explicit send.</summary>
    public bool HasSelectedContext => _selectedContext is not null;
    /// <summary>Identity only: relative path, source ID and exact revision.</summary>
    public string SelectedContextDisplay => _selectedContext is { Hit: var hit }
        ? $"{hit.RelativePath}\n{hit.SourceId}\n{hit.Revision}" : string.Empty;
    /// <summary>Only Core-mapped identities, never model-provided paths or links.</summary>
    public string ContextReferences => _missingEvidence
        ? string.Join("\n", new[] { _referenceText, Text("MissingContextEvidence") }.Where(s => s.Length > 0))
        : _referenceText;
    /// <summary>Whether the transient reference display has content.</summary>
    public bool HasContextReferences => _referenceText.Length != 0 || _missingEvidence;
    /// <summary>Whether the answer mapped the selected source to an offered reference.</summary>
    public bool HasMappedContextReference => _mapped;
    /// <summary>Revalidates and opens the mapped selected hit using the existing document path.</summary>
    public ReactiveCommand<Unit, Unit> OpenContextReferenceCommand { get; }
    /// <summary>Localized action; opening the document clears the transient chat.</summary>
    public string OpenContextReferenceLabel => Text("OpenContextReference");
    /// <summary>Localized selection action.</summary>
    public string SelectContextLabel => Text("SelectContext");
    /// <summary>Localized explicit context-send action.</summary>
    public string SendContextLabel => Text("SendContext");
    /// <summary>Localized transfer and persistence boundary.</summary>
    public string ContextNotice => Text("ContextNotice");
    /// <summary>Localized warning for mapped references.</summary>
    public string ContextReferencesLabel => Text("ContextReferences");

    private void SelectContext()
    {
        EnsureUiThread();
        if (!IsEnabled || IsBusy || IsDisposed || IsStorageOperationPending) return;
        ClearSelectedContext();
        _selectedContext = _contextHost?.Capture();
        NotifyContext();
        if (_selectedContext is null) SetStatus("ContextRejected");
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
        _missingEvidence = _mapped = false;
        this.RaisePropertyChanged(nameof(HasMappedContextReference));
        this.RaisePropertyChanged(nameof(ContextReferences));
        this.RaisePropertyChanged(nameof(HasContextReferences));
    }

    private void NotifyContext()
    {
        this.RaisePropertyChanged(nameof(HasContextHost));
        this.RaisePropertyChanged(nameof(HasSelectedContext));
        this.RaisePropertyChanged(nameof(SelectedContextDisplay));
        this.RaisePropertyChanged(nameof(SelectContextLabel));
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
                    _mapped = result.References.Count == 1;
                    this.RaisePropertyChanged(nameof(HasMappedContextReference));
                    this.RaisePropertyChanged(nameof(ContextReferences));
                    this.RaisePropertyChanged(nameof(HasContextReferences));
                    terminal = "ContextCompleted";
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
        ReferenceEquals(operation.Selection, _selectedContext) && ModelId == operation.ModelId &&
        Prompt == operation.Prompt && SelectedProviderId == operation.ProviderId &&
        operation.Selection is { } selection && _contextHost?.IsCurrent(selection) == true;

    private async Task OpenContextReferenceAsync()
    {
        var operation = await TryStartOperationAsync(OperationKind.OpenReference).ConfigureAwait(false);
        if (operation is null) return;
        var opened = false;
        try
        {
            opened = await _contextHost!.OpenReferenceAsync(operation.Selection!, operation.Cancellation.Token).ConfigureAwait(false);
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
