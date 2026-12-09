using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using System.Reactive;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LocalModelProviderHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ExplicitControlsSelectAndTestOnlyTheBoundSyntheticLocalProvider()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider();
        var viewModel = new LocalModelProviderViewModel(new TextModelProviderCatalog([provider]));
        var view = new LocalModelProviderView { ViewModel = viewModel, DataContext = viewModel };
        var window = new Window { Width = 560, Height = 400, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

            var providerSelector = view.FindControl<ComboBox>("ProviderSelector")!;
            var checkButton = view.FindControl<Button>("CheckConnectionButton")!;
            var loadButton = view.FindControl<Button>("LoadModelsButton")!;
            var modelSelector = view.FindControl<ComboBox>("ModelSelector")!;
            var streamButton = view.FindControl<Button>("ProbeTextStreamButton")!;
            var status = view.FindControl<TextBlock>("ProviderStatus")!;

            Assert.Equal("Noch nicht geprüft.", status.Text);
            Assert.False(checkButton.IsEffectivelyEnabled);
            Assert.False(streamButton.IsEffectivelyEnabled);
            Assert.Equal(0, provider.ConnectionCalls + provider.ModelCalls + provider.StreamCalls);

            providerSelector.SelectedItem = Assert.Single(viewModel.Providers);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(provider.ProviderId, viewModel.SelectedProviderId);
            Assert.Equal(0, provider.ConnectionCalls + provider.ModelCalls + provider.StreamCalls);
            Assert.Same(viewModel.CheckConnectionCommand, checkButton.Command);
            await ExecuteBoundCommandAsync(checkButton);

            Assert.Equal(1, provider.ConnectionCalls);
            Assert.Equal(LocalModelProviderPresentationState.Connected, viewModel.State);
            Assert.Equal("Anbieter erreichbar.", status.Text);
            viewModel.Language = UiLanguage.English;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("Provider is reachable.", status.Text);
            viewModel.Language = UiLanguage.Deutsch;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("Anbieter erreichbar.", status.Text);

            Assert.Same(viewModel.LoadModelsCommand, loadButton.Command);
            await ExecuteBoundCommandAsync(loadButton);
            Assert.Equal(1, provider.ModelCalls);
            Assert.Equal(LocalModelProviderPresentationState.ModelsAvailable, viewModel.State);
            Assert.Equal("Modelle verfügbar. (1)", status.Text);
            Assert.Same(viewModel.Models, modelSelector.ItemsSource);

            modelSelector.SelectedItem = Assert.Single(viewModel.Models);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal("synthetic-model", viewModel.SelectedModelId);
            Assert.True(streamButton.IsEffectivelyEnabled);
            Assert.Equal(0, provider.StreamCalls);
            Assert.Same(viewModel.ProbeTextStreamCommand, streamButton.Command);
            await ExecuteBoundCommandAsync(streamButton);

            Assert.Equal(1, provider.StreamCalls);
            Assert.Equal("synthetic-model", provider.LastModelId);
            Assert.Equal("Reply with one short word: ready.", provider.LastPrompt);
            Assert.Equal(LocalModelProviderPresentationState.StreamSucceeded, viewModel.State);
            Assert.Equal("Textstream erfolgreich.", status.Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    private static async Task ExecuteBoundCommandAsync(Button button)
    {
        await button.WhenAnyValue(control => control.IsEffectivelyEnabled)
            .FirstAsync(enabled => enabled).ToTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(button.Command!.CanExecute(button.CommandParameter));
        await ((ReactiveCommand<Unit, Unit>)button.Command).Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(2));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private sealed class ControlledProvider : ITextModelProvider
    {
        public string ProviderId => "synthetic";
        public int ConnectionCalls { get; private set; }
        public int ModelCalls { get; private set; }
        public int StreamCalls { get; private set; }
        public string? LastModelId { get; private set; }
        public string? LastPrompt { get; private set; }

        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectionCalls++;
            return Task.FromResult(new TextModelProviderStatus(true, 1));
        }

        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ModelCalls++;
            return Task.FromResult<IReadOnlyList<TextModel>>([new TextModel("synthetic-model", "Synthetic model")]);
        }

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StreamCalls++;
            LastModelId = modelId;
            LastPrompt = prompt;
            await Task.Yield();
            yield return new TextModelTextDelta("ready");
            yield return new TextModelStreamCompleted();
        }
    }
}
