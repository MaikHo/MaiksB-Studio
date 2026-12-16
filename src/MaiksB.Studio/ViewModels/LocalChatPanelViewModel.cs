using System.Collections.ObjectModel;
using System.Reactive;
using System.Text;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using ReactiveUI;

namespace MaiksB.Studio.ViewModels;

/// <summary>Explicit, transient single-prompt presentation for an already selected local provider/model.</summary>
public sealed class LocalChatPanelViewModel : ReactiveObject, IDisposable
{
    private readonly StreamTextModelRequest _request;
    private readonly TextModelProviderCatalog _catalog;
    private readonly IUiDispatcher _dispatcher;
    private readonly ObservableCollection<LocalTextModelProviderChoice> _providers;
    private readonly ObservableCollection<TextModel> _models = [];
    private CancellationTokenSource? _active;
    private string? _providerId;
    private TextModel? _model;
    private string _prompt = string.Empty;
    private string _response = string.Empty;
    private string _status;
    private UiLanguage _language;
    private bool _busy;
    private bool _enabled = true;
    private int _epoch;
    private int _disposed;

    /// <summary>Creates the panel without contacting a provider.</summary>
    public LocalChatPanelViewModel(StreamTextModelRequest request, TextModelProviderCatalog catalog,
        IUiDispatcher dispatcher, UiLanguage language = UiLanguage.Deutsch)
    {
        _request = request ?? throw new ArgumentNullException(nameof(request));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _language = language;
        _status = Text("Ready");
        _providers = new ObservableCollection<LocalTextModelProviderChoice>(catalog.Providers.Select(provider =>
            new LocalTextModelProviderChoice(provider.ProviderId, provider.ProviderId switch { "ollama" => "Ollama", "lm-studio" => "LM Studio", _ => provider.ProviderId })));
        Providers = new ReadOnlyObservableCollection<LocalTextModelProviderChoice>(_providers);
        Models = new ReadOnlyObservableCollection<TextModel>(_models);
        var canLoad = this.WhenAnyValue(x => x.SelectedProviderId, x => x.IsBusy, (id, busy) => id is not null && !busy);
        var canSend = this.WhenAnyValue(x => x.SelectedProviderId, x => x.SelectedModel, x => x.Prompt, x => x.IsBusy, x => x.IsEnabled,
            (id, model, prompt, busy, enabled) => id is not null && model is not null && !string.IsNullOrWhiteSpace(prompt) && !busy && enabled);
        LoadModelsCommand = ReactiveCommand.CreateFromTask(LoadModelsAsync, canLoad);
        SendCommand = ReactiveCommand.CreateFromTask(SendAsync, canSend);
        CancelCommand = ReactiveCommand.Create(Cancel, this.WhenAnyValue(x => x.IsBusy));
    }

    /// <summary>Provider choices from the existing catalog; choosing one makes no request.</summary>
    public ReadOnlyObservableCollection<LocalTextModelProviderChoice> Providers { get; }
    /// <summary>Models populated only by the explicit load command.</summary>
    public ReadOnlyObservableCollection<TextModel> Models { get; }
    /// <summary>Gets or sets the explicitly selected catalog provider.</summary>
    public string? SelectedProviderId { get => _providerId; set { if (_providerId == value) return; if (value is not null && !_catalog.TryGetProvider(value, out _)) throw new ArgumentException("Provider is not registered.", nameof(value)); _providerId = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(SelectedProvider)); AdvanceEpoch(); _models.Clear(); SelectedModel = null; Prompt = string.Empty; Response = string.Empty; StatusText = Text("Ready"); } }
    /// <summary>Selected provider item for the ComboBox.</summary>
    public LocalTextModelProviderChoice? SelectedProvider { get => Providers.FirstOrDefault(item => item.Id == SelectedProviderId); set => SelectedProviderId = value?.Id; }
    /// <summary>Gets or sets a model from the explicitly loaded current provider list.</summary>
    public TextModel? SelectedModel { get => _model; set { if (value is not null && !_models.Contains(value)) throw new ArgumentException("Model is not in the current list.", nameof(value)); this.RaiseAndSetIfChanged(ref _model, value); } }
    /// <summary>Prompt submitted only by the explicit send command.</summary>
    public string Prompt { get => _prompt; set => this.RaiseAndSetIfChanged(ref _prompt, value); }
    /// <summary>Plain text response only; no Markdown/HTML/link navigation is applied.</summary>
    public string Response { get => _response; private set => this.RaiseAndSetIfChanged(ref _response, value); }
    /// <summary>Safe localized status.</summary>
    public string StatusText { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }
    /// <summary>Localized labels.</summary>
    public LocalChatLabels Labels => new(Text("Title"), Text("Provider"), Text("Model"), Text("Prompt"), Text("Send"), Text("Cancel"), Text("Notice"));
    /// <summary>Changes UI language without an operation.</summary>
    public UiLanguage Language { get => _language; set { if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value)); this.RaiseAndSetIfChanged(ref _language, value); this.RaisePropertyChanged(nameof(Labels)); StatusText = Text("Ready"); } }
    /// <summary>Indicates an admitted request is running.</summary>
    public bool IsBusy { get => _busy; private set => this.RaiseAndSetIfChanged(ref _busy, value); }
    /// <summary>Whether the containing panel is currently enabled.</summary>
    public bool IsEnabled { get => _enabled; set { if (_enabled == value) return; this.RaiseAndSetIfChanged(ref _enabled, value); if (!value) AdvanceEpoch(); } }
    /// <summary>Loads model choices from the explicitly selected provider.</summary>
    public ReactiveCommand<Unit, Unit> LoadModelsCommand { get; }
    /// <summary>Submits the current prompt only after an explicit command invocation.</summary>
    public ReactiveCommand<Unit, Unit> SendCommand { get; }
    /// <summary>Cooperatively cancels the current provider stream.</summary>
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    private async Task LoadModelsAsync()
    {
        if (_providerId is null || !_catalog.TryGetProvider(_providerId, out var provider) || provider is null) return;
        var epoch = _epoch;
        using var cts = new CancellationTokenSource(); _active = cts;
        try
        {
            var models = await provider.ListModelsAsync(cts.Token).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => { if (epoch == _epoch && IsEnabled && models.Count <= 128) { _models.Clear(); foreach (var model in models) _models.Add(model); SelectedModel = null; } });
        }
        catch (Exception) { await _dispatcher.InvokeAsync(() => { if (epoch == _epoch && IsEnabled) StatusText = Text("Failed"); }); }
        finally { if (ReferenceEquals(_active, cts)) _active = null; }
    }

    private async Task SendAsync()
    {
        if (!_enabled || _providerId is null || _model is null || IsBusy || !_models.Contains(_model)) return;
        var provider = _providerId; var model = _model.Id; var prompt = _prompt; var epoch = _epoch;
        using var cts = new CancellationTokenSource(); _active = cts;
        await _dispatcher.InvokeAsync(() => { IsBusy = true; Response = string.Empty; StatusText = Text("Running"); });
        var output = new StringBuilder(); string terminal = "Failed"; var ended = false;
        try
        {
            await foreach (var item in _request.ExecuteAsync(provider, model, prompt, cts.Token).ConfigureAwait(false))
            {
                if (cts.IsCancellationRequested || epoch != _epoch) break;
                switch (item)
                {
                    case TextModelRequestStreamEvent { StreamEvent: TextModelTextDelta delta }:
                        output.Append(delta.Text);
                        await _dispatcher.InvokeAsync(() => { if (epoch == _epoch && IsEnabled && !cts.IsCancellationRequested) Response = output.ToString(); });
                        break;
                    case TextModelRequestStreamEvent { StreamEvent: TextModelStreamCompleted }:
                        terminal = "Completed"; ended = true; break;
                    case TextModelRequestRejected: terminal = "Rejected"; ended = true; break;
                    case TextModelRequestEndedEarly: terminal = "Early"; ended = true; break;
                    case TextModelRequestCancelled: terminal = "Cancelled"; ended = true; break;
                    case TextModelRequestFailed: terminal = "Failed"; ended = true; break;
                }
                if (ended) break;
            }
        }
        catch (Exception) { terminal = "Failed"; ended = true; }
        finally
        {
            await _dispatcher.InvokeAsync(() => { if (epoch == _epoch && IsEnabled && !cts.IsCancellationRequested) { StatusText = Text(terminal); if (terminal is not "Completed") Response = string.Empty; IsBusy = false; } });
            if (ReferenceEquals(_active, cts)) _active = null;
        }
    }

    /// <summary>Cancels the current operation and advances the publication epoch.</summary>
    public void Cancel() { AdvanceEpoch(); IsBusy = false; StatusText = Text("Cancelled"); }
    private void AdvanceEpoch() { _epoch++; _active?.Cancel(); IsBusy = false; }
    private string Text(string key) => LocalChatText.Get(key, Language);
    /// <summary>Releases resources and invalidates all pending publications.</summary>
    public void Dispose() { if (Interlocked.Exchange(ref _disposed, 1) != 0) return; AdvanceEpoch(); _active?.Dispose(); }
}

/// <summary>Localized control labels for the standalone local chat panel.</summary>
public sealed record LocalChatLabels(string Title, string Provider, string Model, string Prompt, string Send, string Cancel, string Notice);
