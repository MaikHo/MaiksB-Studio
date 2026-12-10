using System.Collections.ObjectModel;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using ReactiveUI.Reactive;
using System.Reactive;
using System.Reactive.Linq;

namespace MaiksB.Studio.ViewModels;

/// <summary>Owns explicit local-provider selection, prompt-free status, model choice, and cancellation.</summary>
public sealed class LocalModelProviderViewModel : ReactiveObject
{
    private const string SyntheticProbePrompt = "Reply with one short word: ready.";
    private readonly TextModelProviderCatalog _catalog;
    private readonly ObservableCollection<TextModel> _models = [];
    private CancellationTokenSource? _activeOperation;
    private string? _selectedProviderId;
    private TextModel? _selectedModel;
    private UiLanguage _language = UiLanguage.Deutsch;
    private LocalModelProviderPresentationState _state = LocalModelProviderPresentationState.NotChecked;
    private bool _isBusy;
    private int _generation;

    /// <summary>Creates the localized presentation module without contacting any provider.</summary>
    public LocalModelProviderViewModel(TextModelProviderCatalog catalog)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        Providers = Array.AsReadOnly(catalog.Providers
            .Select(provider => new LocalTextModelProviderChoice(provider.ProviderId, ProviderName(provider.ProviderId)))
            .ToArray());
        Models = new ReadOnlyObservableCollection<TextModel>(_models);
        var canOperate = this.WhenAnyValue(owner => owner.IsBusy, owner => owner.SelectedProviderId,
            (isBusy, providerId) => !isBusy && providerId is not null);
        var canProbeStream = this.WhenAnyValue(owner => owner.IsBusy, owner => owner.SelectedProviderId,
            owner => owner.SelectedModel, (isBusy, providerId, model) => !isBusy && providerId is not null && model is not null);
        CheckConnectionCommand = ReactiveCommand.CreateFromTask(token => CheckConnectionAsync(token), canOperate);
        LoadModelsCommand = ReactiveCommand.CreateFromTask(token => LoadModelsAsync(token), canOperate);
        ProbeTextStreamCommand = ReactiveCommand.CreateFromTask(token => ProbeTextStreamAsync(token), canProbeStream);
        CancelCommand = ReactiveCommand.Create(CancelPendingOperation, this.WhenAnyValue(owner => owner.IsBusy));
    }

    /// <summary>Stable, provider-neutral choices; selecting one never performs a request.</summary>
    public IReadOnlyList<LocalTextModelProviderChoice> Providers { get; }

    /// <summary>Read-only model choices loaded only after an explicit request.</summary>
    public ReadOnlyObservableCollection<TextModel> Models { get; }

    /// <summary>Gets or sets the currently selected provider registration key.</summary>
    public string? SelectedProviderId
    {
        get => _selectedProviderId;
        set
        {
            if (_selectedProviderId == value) return;
            if (value is not null && !_catalog.TryGetProvider(value, out _))
                throw new ArgumentException("The selected local provider is not registered.", nameof(value));
            _selectedProviderId = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(SelectedProvider));
            AdvanceGeneration();
            _models.Clear();
            SelectedModel = null;
            State = LocalModelProviderPresentationState.NotChecked;
        }
    }

    /// <summary>Gets or sets the selected provider choice for native item controls.</summary>
    public LocalTextModelProviderChoice? SelectedProvider
    {
        get => Providers.FirstOrDefault(provider => provider.Id == SelectedProviderId);
        set => SelectedProviderId = value?.Id;
    }

    /// <summary>Gets or sets the selected model from the most recent explicit list response.</summary>
    public TextModel? SelectedModel
    {
        get => _selectedModel;
        set
        {
            if (value is not null && !_models.Contains(value))
                throw new ArgumentException("A model must be selected from the current provider list.", nameof(value));
            this.RaiseAndSetIfChanged(ref _selectedModel, value);
        }
    }

    /// <summary>Gets the selected model's opaque provider identifier, if any.</summary>
    public string? SelectedModelId => SelectedModel?.Id;

    /// <summary>Gets or sets the language used only to format presentation text.</summary>
    public UiLanguage Language
    {
        get => _language;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            this.RaiseAndSetIfChanged(ref _language, value);
            this.RaisePropertyChanged(nameof(Copy));
            this.RaisePropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>Gets the explicit, culture-independent operation state.</summary>
    public LocalModelProviderPresentationState State
    {
        get => _state;
        private set
        {
            if (_state == value) return;
            this.RaiseAndSetIfChanged(ref _state, value);
            this.RaisePropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>Gets whether a provider operation is currently running.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => this.RaiseAndSetIfChanged(ref _isBusy, value);
    }

    /// <summary>Gets the selected language's localized labels.</summary>
    public LocalModelProviderCopy Copy => LocalModelProviderCopy.For(Language);

    /// <summary>Gets localized status text without changing the state value.</summary>
    public string StatusText => Copy.Status(State, Models.Count);

    /// <summary>Checks the selected endpoint without sending a prompt; no request occurs until this command executes.</summary>
    public ReactiveCommand<Unit, Unit> CheckConnectionCommand { get; }

    /// <summary>Loads models from the selected endpoint only when explicitly executed.</summary>
    public ReactiveCommand<Unit, Unit> LoadModelsCommand { get; }

    /// <summary>Runs a fixed synthetic one-word probe against the explicitly selected listed model.</summary>
    public ReactiveCommand<Unit, Unit> ProbeTextStreamCommand { get; }

    /// <summary>Cancels the active status or model-list operation.</summary>
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    /// <summary>Cancels an active request when its host panel or window closes.</summary>
    public void CancelPendingOperation() => _activeOperation?.Cancel();

    private async Task CheckConnectionAsync(CancellationToken commandToken)
    {
        if (!TryGetSelectedProvider(out var provider)) return;
        await RunAsync(LocalModelProviderPresentationState.Checking, async (generation, token) =>
        {
            var status = await provider.CheckConnectionAsync(token);
            return status.IsAvailable
                ? LocalModelProviderPresentationState.Connected
                : LocalModelProviderPresentationState.Unavailable;
        }, commandToken);
    }

    private async Task LoadModelsAsync(CancellationToken commandToken)
    {
        if (!TryGetSelectedProvider(out var provider)) return;
        await RunAsync(LocalModelProviderPresentationState.LoadingModels, async (generation, token) =>
        {
            var models = await provider.ListModelsAsync(token);
            if (models is null) return LocalModelProviderPresentationState.Failed;
            var boundedModels = models.Take(128).ToArray();
            if (models.Count > boundedModels.Length) return LocalModelProviderPresentationState.Failed;
            if (_generation != generation) return LocalModelProviderPresentationState.NotChecked;
            _models.Clear();
            foreach (var model in boundedModels) _models.Add(model);
            SelectedModel = null;
            return boundedModels.Length == 0
                ? LocalModelProviderPresentationState.NoModels
                : LocalModelProviderPresentationState.ModelsAvailable;
        }, commandToken);
    }

    private async Task ProbeTextStreamAsync(CancellationToken commandToken)
    {
        if (!TryGetSelectedProvider(out var provider) || SelectedModel is not { } model || !_models.Contains(model)) return;
        var modelId = model.Id;
        await RunAsync(LocalModelProviderPresentationState.StreamingProbe, async (generation, token) =>
        {
            var sawText = false;
            var sawCompletion = false;
            await foreach (var streamEvent in provider.StreamAsync(modelId, SyntheticProbePrompt, token).WithCancellation(token))
            {
                if (sawCompletion) return LocalModelProviderPresentationState.Failed;
                switch (streamEvent)
                {
                    case TextModelTextDelta { Text.Length: > 0 }:
                        sawText = true;
                        break;
                    case TextModelStreamCompleted:
                        sawCompletion = true;
                        break;
                    default:
                        return LocalModelProviderPresentationState.Failed;
                }
            }
            return sawText && sawCompletion
                ? LocalModelProviderPresentationState.StreamSucceeded
                : LocalModelProviderPresentationState.Failed;
        }, commandToken);
    }

    private async Task RunAsync(LocalModelProviderPresentationState runningState,
        Func<int, CancellationToken, Task<LocalModelProviderPresentationState>> operation, CancellationToken commandToken)
    {
        if (IsBusy) return;
        var generation = _generation;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(commandToken);
        _activeOperation = cancellation;
        IsBusy = true;
        State = runningState;
        try
        {
            var completedState = await operation(generation, cancellation.Token);
            if (generation == _generation) State = completedState;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (generation == _generation) State = LocalModelProviderPresentationState.Cancelled;
        }
        catch (TextModelProviderException error)
        {
            if (generation == _generation) State = StateFor(error.Kind);
        }
        catch (Exception)
        {
            if (generation == _generation) State = LocalModelProviderPresentationState.Failed;
        }
        finally
        {
            if (ReferenceEquals(_activeOperation, cancellation)) _activeOperation = null;
            IsBusy = false;
        }
    }

    private bool TryGetSelectedProvider(out ITextModelProvider provider)
    {
        if (_selectedProviderId is not null && _catalog.TryGetProvider(_selectedProviderId, out var found) && found is not null)
        {
            provider = found;
            return true;
        }
        provider = null!;
        return false;
    }

    private void AdvanceGeneration()
    {
        _generation++;
        _activeOperation?.Cancel();
    }

    private static string ProviderName(string id) => id switch
    {
        "ollama" => "Ollama",
        "lm-studio" => "LM Studio",
        _ => id
    };

    private static LocalModelProviderPresentationState StateFor(TextModelProviderErrorKind kind) => kind switch
    {
        TextModelProviderErrorKind.ConnectionFailed => LocalModelProviderPresentationState.ConnectionFailed,
        TextModelProviderErrorKind.TimedOut => LocalModelProviderPresentationState.TimedOut,
        TextModelProviderErrorKind.RequestRejected => LocalModelProviderPresentationState.RequestRejected,
        TextModelProviderErrorKind.ModelUnavailable => LocalModelProviderPresentationState.ModelUnavailable,
        TextModelProviderErrorKind.ModelNotLocal => LocalModelProviderPresentationState.ModelNotLocal,
        TextModelProviderErrorKind.InvalidResponse => LocalModelProviderPresentationState.InvalidResponse,
        TextModelProviderErrorKind.ResponseLimitExceeded => LocalModelProviderPresentationState.ResponseLimitExceeded,
        _ => LocalModelProviderPresentationState.Failed
    };
}

/// <summary>A selectable provider identifier and its safe presentation label.</summary>
/// <param name="Id">Stable catalog identifier.</param>
/// <param name="DisplayName">Safe display name rendered as text.</param>
public sealed record LocalTextModelProviderChoice(string Id, string DisplayName);
