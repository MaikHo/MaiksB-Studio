using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Linq;
using System.Text;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Explicit, transient single-prompt presentation for an already selected local provider/model.</summary>
public sealed partial class LocalChatPanelViewModel : ReactiveObject, IDisposable
{
    private enum OperationKind { LoadModels, Send }

    /// <summary>Owns its cancellation source from admission through provider drain and terminal presentation.</summary>
    private sealed class Operation(OperationKind kind, int epoch, string providerId, string? modelId, string? prompt)
    {
        public OperationKind Kind { get; } = kind;
        public int Epoch { get; } = epoch;
        public string ProviderId { get; } = providerId;
        public string? ModelId { get; } = modelId;
        public string? Prompt { get; } = prompt;
        public CancellationTokenSource Cancellation { get; } = new();
        public volatile bool Invalidated;
    }
    private sealed record TerminalPresentation(Operation Owner, string StatusKey, bool ClearResponse);

    private readonly StreamTextModelRequest _request;
    private readonly TextModelProviderCatalog _catalog;
    private readonly IUiDispatcher _dispatcher;
    private readonly ObservableCollection<TextModel> _models = [];
    private Operation? _active;
    private TerminalPresentation? _pendingTerminalPresentation;
    private string? _providerId;
    private TextModel? _model;
    private string? _manualModelId;
    private string _prompt = string.Empty;
    private string _response = string.Empty;
    private string _statusText;
    private string _statusKey = "Ready";
    private UiLanguage _language;
    private bool _busy;
    private bool _enabled = true;
    private int _epoch;
    private int _disposeRequested;

    /// <summary>Optional window admission guarding explicit persistence during controlled shutdown.</summary>
    internal WorkspaceOperationLifecycle? WindowOperations { get; set; }

    /// <summary>Creates the panel without contacting a provider.</summary>
    public LocalChatPanelViewModel(StreamTextModelRequest request, TextModelProviderCatalog catalog,
        IUiDispatcher dispatcher, UiLanguage language = UiLanguage.Deutsch, bool manualModelEntry = false)
    {
        _request = request ?? throw new ArgumentNullException(nameof(request));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        ManualModelEntry = manualModelEntry;
        _enabled = !manualModelEntry;
        _language = language;
        _statusText = Text(_statusKey);
        Providers = Array.AsReadOnly(catalog.Providers.Select(provider =>
            new LocalTextModelProviderChoice(provider.ProviderId, provider.ProviderId switch
            {
                "ollama" => "Ollama", "lm-studio" => "LM Studio", _ => provider.ProviderId
            })).ToArray());
        Models = new ReadOnlyObservableCollection<TextModel>(_models);
        SaveConversationCommand = ReactiveCommand.CreateFromTask(() => PersistAsync(true), this.WhenAnyValue(x => x.CanSaveConversation));
        OpenConversationCommand = ReactiveCommand.CreateFromTask(() => PersistAsync(false), this.WhenAnyValue(x => x.CanOpenConversation));
        var canLoad = this.WhenAnyValue(x => x.SelectedProviderId, x => x.IsBusy, x => x.IsEnabled,
            (id, busy, enabled) => !ManualModelEntry && id is not null && !busy && enabled && !IsDisposed);
        var canSend = this.WhenAnyValue(x => x.SelectedProviderId, x => x.ModelId, x => x.Prompt,
            x => x.IsBusy, x => x.IsEnabled,
            (id, model, prompt, busy, enabled) => id is not null && !string.IsNullOrWhiteSpace(model) &&
                !string.IsNullOrWhiteSpace(prompt) && !busy && enabled && !IsDisposed);
        var storageIdle = this.WhenAnyValue(x => x.IsStorageOperationPending).Select(pending => !pending);
        LoadModelsCommand = ReactiveCommand.CreateFromTask(LoadModelsAsync, canLoad.CombineLatest(storageIdle, (ready, idle) => ready && idle));
        SendCommand = ReactiveCommand.CreateFromTask(SendAsync, canSend.CombineLatest(storageIdle, (ready, idle) => ready && idle));
        CancelCommand = ReactiveCommand.Create(Cancel, this.WhenAnyValue(x => x.IsBusy));
    }

    /// <summary>The shell accepts a model ID without fetching a model list.</summary>
    public bool ManualModelEntry { get; }

    /// <summary>Explicit local model choice for the shell only.</summary>
    public string? ModelId
    {
        get => ManualModelEntry ? _manualModelId : SelectedModel?.Id;
        set
        {
            EnsureUiThread();
            if (ManualModelEntry && _manualModelId != value)
            {
                ResetSnapshot();
                this.RaiseAndSetIfChanged(ref _manualModelId, value);
            }
        }
    }

    internal void ClosePanel()
    {
        IsEnabled = false;
        SelectedProviderId = null;
        ModelId = null;
        ClearWorkspaceContent();
    }

    /// <summary>Provider choices from the existing catalog; choosing one makes no request.</summary>
    public IReadOnlyList<LocalTextModelProviderChoice> Providers { get; }
    /// <summary>Models populated only by the explicit load command.</summary>
    public ReadOnlyObservableCollection<TextModel> Models { get; }
    /// <summary>Gets or sets the explicitly selected catalog provider.</summary>
    public string? SelectedProviderId
    {
        get => _providerId;
        set
        {
            EnsureUiThread();
            if (_providerId == value) return;
            if (value is not null && !_catalog.TryGetProvider(value, out _))
                throw new ArgumentException("Provider is not registered.", nameof(value));
            ResetSnapshot();
            _providerId = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(SelectedProvider));
            if (Volatile.Read(ref _active) is null) _epoch++;
            InvalidateActiveOperation();
            _models.Clear();
            SelectedModel = null;
            ModelId = null;
            Prompt = string.Empty;
            Response = string.Empty;
            if (Volatile.Read(ref _active) is null) SetStatus("Ready");
        }
    }
    /// <summary>Selected provider item for the ComboBox.</summary>
    public LocalTextModelProviderChoice? SelectedProvider
    {
        get => Providers.FirstOrDefault(item => item.Id == SelectedProviderId);
        set => SelectedProviderId = value?.Id;
    }
    /// <summary>Gets or sets a model from the explicitly loaded current provider list.</summary>
    public TextModel? SelectedModel
    {
        get => _model;
        set
        {
            EnsureUiThread();
            if (value is not null && !_models.Contains(value))
                throw new ArgumentException("Model is not in the current list.", nameof(value));
            if (_model != value) ResetSnapshot();
            this.RaiseAndSetIfChanged(ref _model, value);
            this.RaisePropertyChanged(nameof(ModelId));
        }
    }
    /// <summary>Prompt submitted only by the explicit send command.</summary>
    public string Prompt { get => _prompt; set { EnsureUiThread(); if (_prompt != value) ResetSnapshot(); this.RaiseAndSetIfChanged(ref _prompt, value); } }
    /// <summary>Plain text response only; no Markdown/HTML/link navigation is applied.</summary>
    public string Response { get => _response; private set => this.RaiseAndSetIfChanged(ref _response, value); }
    /// <summary>Safe localized status corresponding to the current operation state.</summary>
    public string StatusText { get => _statusText; private set => this.RaiseAndSetIfChanged(ref _statusText, value); }
    /// <summary>Localized labels.</summary>
    public LocalChatLabels Labels => new(Text("Title"), Text("Provider"), Text(ManualModelEntry ? "ModelId" : "Model"), Text("Prompt"), Text("Send"), Text("Cancel"), Text("Notice"));
    /// <summary>Changes UI language without changing operation status.</summary>
    public UiLanguage Language
    {
        get => _language;
        set
        {
            EnsureUiThread();
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_language == value) return;
            this.RaiseAndSetIfChanged(ref _language, value);
            this.RaisePropertyChanged(nameof(Labels));
            NotifyStorage();
            if (Volatile.Read(ref _pendingTerminalPresentation) is not null) SynchronizePresentationAfterReactivation();
            else StatusText = Text(_statusKey);
        }
    }
    /// <summary>Indicates an admitted provider operation, including cancellation drain, is still active.</summary>
    public bool IsBusy { get => _busy; private set { this.RaiseAndSetIfChanged(ref _busy, value); NotifyStorage(); } }
    /// <summary>Manual model entry is editable only outside provider and storage operations.</summary>
    public bool CanEditManualModel => !IsBusy && !IsStorageOperationPending;
    /// <summary>Whether a drained operation still needs UI-thread reconciliation before another admission.</summary>
    public bool IsPresentationSynchronizationPending => Volatile.Read(ref _pendingTerminalPresentation) is not null;
    /// <summary>Whether the containing panel is currently enabled.</summary>
    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            EnsureUiThread();
            if (_enabled == value)
            {
                if (value) SynchronizePresentationAfterReactivation();
                return;
            }
            try { this.RaiseAndSetIfChanged(ref _enabled, value); }
            finally
            {
                if (!value) { ResetSnapshot(); InvalidateActiveOperation(); }
                else SynchronizePresentationAfterReactivation();
                NotifyStorage();
            }
        }
    }
    /// <summary>Loads model choices from the explicitly selected provider.</summary>
    public ReactiveCommand<Unit, Unit> LoadModelsCommand { get; }
    /// <summary>Submits the current prompt only after an explicit command invocation.</summary>
    public ReactiveCommand<Unit, Unit> SendCommand { get; }
    /// <summary>Requests cooperative cancellation; admission remains closed until provider work drains.</summary>
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    private bool IsDisposed => Volatile.Read(ref _disposeRequested) != 0;

    private async Task LoadModelsAsync()
    {
        var operation = await TryStartOperationAsync(OperationKind.LoadModels).ConfigureAwait(false);
        if (operation is null) return;
        string terminal = "Failed";
        try
        {
            if (!_catalog.TryGetProvider(operation.ProviderId, out var provider) || provider is null) return;
            var models = await provider.ListModelsAsync(operation.Cancellation.Token).ConfigureAwait(false);
            if (models is null || models.Count > 128) return;
            terminal = "ModelsLoaded";
            await _dispatcher.InvokeAsync(() =>
            {
                if (!IsCurrent(operation)) return;
                _models.Clear();
                foreach (var model in models) _models.Add(model);
                SelectedModel = null;
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (operation.Cancellation.IsCancellationRequested) { }
        catch (Exception) { terminal = "Failed"; }
        finally { await FinishOperationAsync(operation, terminal).ConfigureAwait(false); }
    }

    private async Task SendAsync()
    {
        var operation = await TryStartOperationAsync(OperationKind.Send).ConfigureAwait(false);
        if (operation is null) return;
        var output = new StringBuilder();
        string terminal = "Failed";
        try
        {
            await foreach (var item in _request.ExecuteAsync(operation.ProviderId, operation.ModelId,
                               operation.Prompt, operation.Cancellation.Token).ConfigureAwait(false))
            {
                if (operation.Cancellation.IsCancellationRequested) break;
                switch (item)
                {
                    case TextModelRequestStreamEvent { StreamEvent: TextModelTextDelta delta }:
                        output.Append(delta.Text);
                        await _dispatcher.InvokeAsync(() =>
                        {
                            if (IsCurrent(operation)) Response = output.ToString();
                        }).ConfigureAwait(false);
                        break;
                    case TextModelRequestStreamEvent { StreamEvent: TextModelStreamCompleted }:
                        terminal = "Completed";
                        goto StreamEnded;
                    case TextModelRequestRejected:
                        terminal = "Rejected";
                        goto StreamEnded;
                    case TextModelRequestEndedEarly:
                        terminal = "Early";
                        goto StreamEnded;
                    case TextModelRequestCancelled:
                        terminal = "Cancelled";
                        goto StreamEnded;
                    case TextModelRequestFailed:
                        terminal = "Failed";
                        goto StreamEnded;
                }
            }
        StreamEnded:;
        }
        catch (OperationCanceledException) when (operation.Cancellation.IsCancellationRequested) { }
        catch (Exception) { terminal = "Failed"; }
        finally { await FinishOperationAsync(operation, terminal).ConfigureAwait(false); }
    }

    private async Task<Operation?> TryStartOperationAsync(OperationKind kind)
    {
        Operation? admitted = null;
        try
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (ManualModelEntry && kind == OperationKind.LoadModels) return;
                if (IsDisposed || !_enabled || _providerId is null || IsStorageOperationPending ||
                    Volatile.Read(ref _pendingTerminalPresentation) is not null || Volatile.Read(ref _active) is not null) return;
                if (kind == OperationKind.Send && (string.IsNullOrWhiteSpace(ModelId) ||
                    (!ManualModelEntry && (_model is null || !_models.Contains(_model))) || string.IsNullOrWhiteSpace(_prompt))) return;
                var candidate = new Operation(kind, _epoch, _providerId,
                    kind == OperationKind.Send ? ModelId : null,
                    kind == OperationKind.Send ? _prompt : null);
                if (Interlocked.CompareExchange(ref _active, candidate, null) is not null)
                {
                    candidate.Cancellation.Dispose();
                    return;
                }
                admitted = candidate;
                try
                {
                    ResetSnapshot();
                    _sendRevision = _revision;
                    IsBusy = true;
                    if (kind == OperationKind.Send) Response = string.Empty;
                    SetStatus(kind == OperationKind.Send ? "Running" : "Loading");
                }
                catch
                {
                    Interlocked.CompareExchange(ref _active, null, candidate);
                    admitted = null;
                    candidate.Cancellation.Dispose();
                    try { IsBusy = false; } catch { }
                    throw;
                }
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (admitted is not null) ReleaseOperation(admitted);
            return null;
        }
        return admitted;
    }

    private async Task FinishOperationAsync(Operation operation, string terminal)
    {
        // Publish a complete immutable handoff before invoking the dispatcher. Admission remains
        // closed by both this reference and the active operation until UI reconciliation succeeds.
        var invalidated = operation.Invalidated || operation.Epoch != Volatile.Read(ref _epoch) ||
            !Volatile.Read(ref _enabled) || IsDisposed;
        var terminalKey = invalidated ? "Cancelled" : terminal;
        var pending = new TerminalPresentation(operation, terminalKey,
            invalidated || operation.Kind == OperationKind.Send && terminalKey != "Completed");
        Volatile.Write(ref _pendingTerminalPresentation, pending);
        try
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(Volatile.Read(ref _pendingTerminalPresentation), pending) ||
                    !ReferenceEquals(Volatile.Read(ref _active), operation)) return;
                var stale = operation.Invalidated || operation.Epoch != _epoch || !IsEnabled || IsDisposed;
                if (stale)
                {
                    Response = string.Empty;
                    SetStatus(operation.Invalidated || !IsEnabled || IsDisposed ? "Cancelled" : "Ready");
                }
                else
                {
                    if (pending.ClearResponse) Response = string.Empty;
                    SetStatus(terminal);
                }
                IsBusy = false;
                Interlocked.CompareExchange(ref _pendingTerminalPresentation, null, pending);
                Interlocked.CompareExchange(ref _active, null, operation);
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Drain is complete, but bindable state is not authoritative until a live UI sync runs.
            try { _dispatcher.Post(SynchronizePresentationAfterReactivation); }
            catch (Exception) { /* A real panel reattachment retries this synchronization. */ }
        }
        finally { ReleaseOperation(operation); }
    }

    private void ReleaseOperation(Operation operation)
    {
        Interlocked.CompareExchange(ref _active, null, operation);
        try { operation.Cancellation.Dispose(); } catch (ObjectDisposedException) { }
    }

    private bool IsCurrent(Operation operation) => ReferenceEquals(Volatile.Read(ref _active), operation) &&
        operation.Epoch == _epoch && !operation.Cancellation.IsCancellationRequested && IsEnabled && !IsDisposed;

    /// <summary>Reconciles deferred terminal state when the actual panel is attached to a live UI dispatcher.</summary>
    private void SynchronizePresentationAfterReactivation()
    {
        EnsureUiThread();
        var pending = Volatile.Read(ref _pendingTerminalPresentation);
        var active = Volatile.Read(ref _active);
        if (pending is not null && ReferenceEquals(active, pending.Owner))
        {
            // The completion handoff has drained provider work and published its terminal snapshot;
            // a reactivation racing its final release may safely finish that release on the UI thread.
            ReleaseOperation(pending.Owner);
            active = Volatile.Read(ref _active);
        }
        if (pending is null)
        {
            IsBusy = active is not null;
            if (active?.Invalidated == true) SetStatus("Cancelling");
            return;
        }
        if (active is not null) return;

        var stale = pending.Owner.Invalidated || pending.Owner.Epoch != _epoch || !IsEnabled || IsDisposed;
        try
        {
            if (pending.ClearResponse || stale) Response = string.Empty;
            SetStatus(pending.Owner.Invalidated || !IsEnabled || IsDisposed
                ? "Cancelled" : pending.Owner.Epoch != _epoch ? "Ready" : pending.StatusKey);
            IsBusy = false;
        }
        catch { return; } // Keep admission closed until a later live UI synchronization succeeds.
        Interlocked.CompareExchange(ref _pendingTerminalPresentation, null, pending);
        try { this.RaisePropertyChanged(nameof(IsPresentationSynchronizationPending)); } catch (Exception) { }
    }

    /// <summary>Requests cooperative cancellation while retaining exclusive admission until the provider drains.</summary>
    public void Cancel()
    {
        if (!_dispatcher.CheckAccess())
        {
            try { _dispatcher.Post(Cancel); } catch (Exception) { }
            return;
        }
        InvalidateActiveOperation();
    }

    private void InvalidateActiveOperation()
    {
        EnsureUiThread();
        var operation = Volatile.Read(ref _active);
        if (operation is null) return;
        if (!operation.Invalidated)
        {
            operation.Invalidated = true;
            _epoch++;
            if (operation.Kind == OperationKind.Send)
            {
                try { Response = string.Empty; } catch (Exception) { }
            }
        }
        try { SetStatus("Cancelling"); } catch (Exception) { }
        try { operation.Cancellation.Cancel(); } catch (Exception) { }
    }

    private void SetStatus(string key)
    {
        EnsureUiThread();
        if (key == "Completed" && _sendRevision == _revision && !string.IsNullOrWhiteSpace(Response))
            _completed = true;
        _statusKey = key;
        StatusText = Text(key);
    }

    private string Text(string key) => LocalChatText.Get(key, Language);

    private void EnsureUiThread()
    {
        if (!_dispatcher.CheckAccess()) throw new InvalidOperationException("Chat presentation state must be changed on the UI thread.");
    }

    /// <summary>Closes admission immediately and requests cancellation; the active operation retains its source until drain.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) != 0) return;
        void CloseOnUi()
        {
            try { this.RaisePropertyChanged(nameof(IsEnabled)); }
            catch (Exception) { }
            finally { ClearWorkspaceContent(); InvalidateActiveOperation(); }
        }
        if (_dispatcher.CheckAccess()) CloseOnUi();
        else
        {
            try { _dispatcher.Post(CloseOnUi); }
            catch (Exception)
            {
                var operation = Volatile.Read(ref _active);
                try { operation?.Cancellation.Cancel(); } catch (Exception) { }
            }
        }
    }
}

/// <summary>Localized control labels for the standalone local chat panel.</summary>
public sealed record LocalChatLabels(string Title, string Provider, string Model, string Prompt, string Send, string Cancel, string Notice);
