using System.Globalization;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

public sealed class LocalModelProviderPresentationTests
{
    [Fact]
    public void DesktopCompositionResolvesOptionalProvidersWithoutStartupRequests()
    {
        using var services = DesktopServices.CreateProvider();
        var vm = services.GetRequiredService<LocalModelProviderViewModel>();
        var catalog = services.GetRequiredService<TextModelProviderCatalog>();
        var providers = services.GetServices<ITextModelProvider>();

        Assert.Equal(new[] { "lm-studio", "ollama" }, catalog.Providers.Select(provider => provider.ProviderId));
        Assert.Equal(2, providers.Count());
        Assert.Equal(LocalModelProviderPresentationState.NotChecked, vm.State);
        Assert.Null(vm.SelectedProviderId);
        Assert.Empty(vm.Models);
        Assert.All(vm.Providers, choice => Assert.NotEmpty(choice.DisplayName));
    }

    [Fact]
    public async Task ProviderSelectionIsInertAndExplicitModelRequestUsesLocalizedCultureIndependentState()
    {
        var stub = new ControlledProvider();
        var vm = CreateViewModel(stub);
        vm.SelectedProviderId = "synthetic";

        Assert.Equal(0, stub.ConnectionCalls);
        Assert.Equal(0, stub.ModelCalls);
        Assert.Equal(0, stub.StreamCalls);
        Assert.Equal(LocalModelProviderPresentationState.NotChecked, vm.State);

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            await vm.CheckConnectionCommand.Execute().ToTask();
            Assert.Equal(1, stub.ConnectionCalls);
            Assert.Equal(LocalModelProviderPresentationState.Connected, vm.State);
            Assert.Equal("Anbieter erreichbar.", vm.StatusText);
            vm.Language = UiLanguage.English;
            Assert.Equal("Provider is reachable.", vm.StatusText);
            vm.Language = UiLanguage.Deutsch;
            Assert.Equal("Anbieter erreichbar.", vm.StatusText);

            await vm.LoadModelsCommand.Execute().ToTask();

            Assert.Equal(1, stub.ModelCalls);
            Assert.Equal(LocalModelProviderPresentationState.ModelsAvailable, vm.State);
            var selected = Assert.Single(vm.Models);
            Assert.Equal("local-model", selected.Id);
            vm.SelectedModel = selected;
            Assert.Equal("local-model", vm.SelectedModelId);
            Assert.Equal(0, stub.StreamCalls);
            Assert.Equal("Modelle verfügbar. (1)", vm.StatusText);
            vm.Language = UiLanguage.English;
            Assert.Equal("Models available. (1)", vm.StatusText);
            Assert.Equal(LocalModelProviderPresentationState.ModelsAvailable, vm.State);

            await vm.ProbeTextStreamCommand.CanExecute.FirstAsync(canExecute => canExecute)
                .ToTask().WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);
            await vm.ProbeTextStreamCommand.Execute().ToTask();
            Assert.Equal(1, stub.StreamCalls);
            Assert.Equal("local-model", stub.LastModelId);
            Assert.Equal("Reply with one short word: ready.", stub.LastPrompt);
            Assert.Equal(LocalModelProviderPresentationState.StreamSucceeded, vm.State);
            Assert.Equal("Text stream succeeded.", vm.StatusText);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Fact]
    public async Task ConfiguredTimeoutAndUserCancellationHaveDifferentStates()
    {
        var timeoutProvider = new ControlledProvider
        {
            Check = _ => Task.FromException<TextModelProviderStatus>(
                new TextModelProviderException(TextModelProviderErrorKind.TimedOut))
        };
        var timedOut = CreateViewModel(timeoutProvider);
        timedOut.SelectedProviderId = "synthetic";
        await timedOut.CheckConnectionCommand.Execute().ToTask();
        Assert.Equal(LocalModelProviderPresentationState.TimedOut, timedOut.State);
        Assert.Equal("Zeitüberschreitung beim lokalen Anbieter.", timedOut.StatusText);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationProvider = new ControlledProvider
        {
            Check = async token =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new TextModelProviderStatus(true, 1);
            }
        };
        var cancelled = CreateViewModel(cancellationProvider);
        cancelled.SelectedProviderId = "synthetic";
        var check = cancelled.CheckConnectionCommand.Execute().ToTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);
        await cancelled.CancelCommand.Execute().ToTask();
        await check.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(LocalModelProviderPresentationState.Cancelled, cancelled.State);
        Assert.False(cancelled.IsBusy);
        Assert.Equal(1, cancellationProvider.ConnectionCalls);
    }

    [Fact]
    public async Task PromptFreeCheckCanReportUnavailableWithoutLoadingModels()
    {
        var stub = new ControlledProvider
        {
            Check = _ => Task.FromResult(new TextModelProviderStatus(false, 0))
        };
        var vm = CreateViewModel(stub);
        vm.SelectedProviderId = "synthetic";

        await vm.CheckConnectionCommand.Execute().ToTask();

        Assert.Equal(LocalModelProviderPresentationState.Unavailable, vm.State);
        Assert.Equal("Anbieter nicht verfügbar.", vm.StatusText);
        Assert.Equal(1, stub.ConnectionCalls);
        Assert.Equal(0, stub.ModelCalls);
        Assert.Equal(0, stub.StreamCalls);
    }

    [Fact]
    public async Task ExplicitSyntheticStreamProbeCanBeCancelledAndDoesNotRetainPartialText()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new ControlledProvider
        {
            Stream = (modelId, prompt, token) => WaitForStreamAsync(entered, token)
        };
        var vm = CreateViewModel(stub);
        vm.SelectedProviderId = "synthetic";
        await vm.LoadModelsCommand.Execute().ToTask();
        vm.SelectedModel = Assert.Single(vm.Models);

        Assert.Equal(0, stub.StreamCalls);
        var probe = vm.ProbeTextStreamCommand.Execute().ToTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(LocalModelProviderPresentationState.StreamingProbe, vm.State);
        await vm.CancelCommand.Execute().ToTask();
        await probe.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LocalModelProviderPresentationState.Cancelled, vm.State);
        Assert.Equal("Vorgang abgebrochen.", vm.StatusText);
        Assert.False(vm.IsBusy);
        Assert.Equal("Reply with one short word: ready.", stub.LastPrompt);
    }

    [Fact]
    public async Task TypedProviderFailureIsLocalizedWithoutShowingExceptionText()
    {
        var error = new TextModelProviderException(TextModelProviderErrorKind.RequestRejected);
        var stub = new ControlledProvider
        {
            Check = _ => Task.FromException<TextModelProviderStatus>(error)
        };
        var vm = CreateViewModel(stub);
        vm.SelectedProviderId = "synthetic";
        await vm.CheckConnectionCommand.Execute().ToTask();

        Assert.Equal(LocalModelProviderPresentationState.RequestRejected, vm.State);
        Assert.Equal("Anbieter hat die Anfrage abgelehnt.", vm.StatusText);
        Assert.DoesNotContain(error.Message, vm.StatusText, StringComparison.Ordinal);
        vm.Language = UiLanguage.English;
        Assert.Equal("The provider rejected the request.", vm.StatusText);
        Assert.Equal(LocalModelProviderPresentationState.RequestRejected, vm.State);
    }

    [Fact]
    public async Task ChangingProviderInvalidatesAndCancelsTheOldPresentationResult()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new ControlledProvider("first")
        {
            Check = async token =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new TextModelProviderStatus(true, 1);
            }
        };
        var second = new ControlledProvider("second");
        var vm = CreateViewModel(first, second);
        vm.SelectedProviderId = "first";
        var check = vm.CheckConnectionCommand.Execute().ToTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);

        vm.SelectedProviderId = "second";
        await check.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(LocalModelProviderPresentationState.NotChecked, vm.State);
        Assert.False(vm.IsBusy);
        Assert.Equal(0, second.ConnectionCalls);
    }

    private static LocalModelProviderViewModel CreateViewModel(params ControlledProvider[] providers) =>
        new(new TextModelProviderCatalog(providers));

    private static async IAsyncEnumerable<TextModelStreamEvent> WaitForStreamAsync(
        TaskCompletionSource entered, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        entered.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        yield break;
    }

    private sealed class ControlledProvider(string providerId = "synthetic") : ITextModelProvider
    {
        public int ConnectionCalls { get; private set; }
        public int ModelCalls { get; private set; }
        public int StreamCalls { get; private set; }
        public string? LastModelId { get; private set; }
        public string? LastPrompt { get; private set; }
        public Func<CancellationToken, Task<TextModelProviderStatus>> Check { get; init; } = _ =>
            Task.FromResult(new TextModelProviderStatus(true, 1));
        public Func<CancellationToken, Task<IReadOnlyList<TextModel>>> List { get; init; } = _ =>
            Task.FromResult<IReadOnlyList<TextModel>>([new TextModel("local-model", "Local model")]);
        public Func<string, string, CancellationToken, IAsyncEnumerable<TextModelStreamEvent>> Stream { get; init; } =
            static (_, _, token) => SuccessfulStreamAsync(token);

        public string ProviderId => providerId;

        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            ConnectionCalls++;
            return Check(cancellationToken);
        }

        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
        {
            ModelCalls++;
            return List(cancellationToken);
        }

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            StreamCalls++;
            LastModelId = modelId;
            LastPrompt = prompt;
            await foreach (var streamEvent in Stream(modelId, prompt, cancellationToken).WithCancellation(cancellationToken))
                yield return streamEvent;
        }

        private static async IAsyncEnumerable<TextModelStreamEvent> SuccessfulStreamAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return new TextModelTextDelta("ready");
            yield return new TextModelStreamCompleted();
        }
    }
}
