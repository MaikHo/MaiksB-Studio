using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using System.Reactive.Threading.Tasks;
using System.Reactive;
using System.Runtime.CompilerServices;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LocalChatPanelHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task StandalonePanelRequiresAnExplicitSendAndRendersPlainTextInBothLanguages()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new FakeProvider();
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher());
        var view = new LocalChatPanelView { DataContext = vm, Width = 600 };
        var window = new Window { Content = view, Width = 620, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            Assert.Equal(0, provider.StreamCalls);
            Assert.Equal("Bereit. Keine Anfrage wurde gesendet.", vm.StatusText);
            Assert.Equal("Erst der bewusste Klick auf „Nachricht senden“ übergibt den eingegebenen Text an den ausgewählten lokalen Anbieter. Localhost bestätigt weder das Backend noch dessen Serverprotokolle.", vm.Labels.Notice);

            var providerSelector = view.FindControl<ComboBox>("ChatProviderSelector")!;
            providerSelector.SelectedItem = vm.Providers.Single();
            Assert.Equal("synthetic", vm.SelectedProviderId);
            var load = view.FindControl<Button>("ChatLoadModelsButton")!;
            Assert.Same(vm.LoadModelsCommand, load.Command);
            await ((ReactiveCommand<Unit, Unit>)load.Command!).Execute().ToTask();
            var modelSelector = view.FindControl<ComboBox>("ChatModelSelector")!;
            modelSelector.SelectedItem = vm.Models.Single();
            Assert.Equal(vm.Models.Single(), vm.SelectedModel);
            var promptInput = view.FindControl<TextBox>("ChatPromptInput")!;
            promptInput.Text = "show <b>literal</b> https://example.invalid";
            Assert.Equal(promptInput.Text, vm.Prompt);
            var send = view.FindControl<Button>("ChatSendButton")!;
            Assert.True(send.IsVisible);
            Assert.Equal("Nachricht senden", AutomationProperties.GetName(send) ?? (send.Content as string));
            Assert.Same(vm.SendCommand, send.Command);
            Assert.Equal(0, provider.StreamCalls);
            await ((ReactiveCommand<Unit, Unit>)send.Command!).Execute().ToTask();
            Assert.Equal(1, provider.StreamCalls);
            Assert.Equal("show <b>literal</b> https://example.invalid", provider.LastPrompt);
            Assert.Equal("plain <a>text</a> https://example.invalid", vm.Response);
            Assert.Equal("Antwort abgeschlossen.", vm.StatusText);

            vm.Language = UiLanguage.English;
            Assert.Equal("Send message", vm.Labels.Send);
            Assert.Contains("Only clicking Send message", vm.Labels.Notice);
            Assert.Equal("Ready. No request was sent.", vm.StatusText);
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded); }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task LateProviderFragmentAfterCancelIsNeverPublished()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new FakeProvider { HoldStream = true };
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher());
        vm.SelectedProviderId = "synthetic";
        await vm.LoadModelsCommand.Execute().ToTask();
        vm.SelectedModel = vm.Models.Single();
        vm.Prompt = "synthetic prompt";

        var run = vm.SendCommand.Execute().ToTask();
        await provider.StreamEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.Cancel();
        provider.Release.TrySetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(string.Empty, vm.Response);
        Assert.Equal("Anfrage abgebrochen.", vm.StatusText);
        Assert.False(vm.IsBusy);
        Assert.Equal(1, provider.StreamCalls);
    }

    private sealed class TestDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class FakeProvider : ITextModelProvider
    {
        public bool HoldStream { get; init; }
        public TaskCompletionSource StreamEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int StreamCalls { get; private set; }
        public string? LastPrompt { get; private set; }
        public string ProviderId => "synthetic";
        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) => Task.FromResult(new TextModelProviderStatus(true, 1));
        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TextModel>>([new("model-x", "Synthetic model")]);
        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            StreamCalls++; LastPrompt = prompt;
            StreamEntered.TrySetResult();
            if (HoldStream) await Release.Task;
            await Task.Yield();
            yield return new TextModelTextDelta("plain ");
            yield return new TextModelTextDelta("<a>text</a> https://example.invalid");
            yield return new TextModelStreamCompleted();
        }
    }
}
