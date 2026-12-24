using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using System.Reactive.Threading.Tasks;
using System.Reactive.Linq;
using System.Reactive;
using System.Runtime.CompilerServices;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using ReactiveUI;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed partial class LocalChatPanelHeadlessTests
{
    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    public async Task MainWindowChatEntryRequiresExplicitTargetActivationBeforeSyntheticRequests(string providerId)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var factory = new ProfiledProviderFactory(providerId);
        using var services = DesktopServices.CreateProvider(factory);
        var window = services.GetRequiredService<MainWindow>();
        try
        {
            window.Show();
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var chat = window.ViewModel!.Chat!;
            Assert.Equal(0, factory.CreatedProfiles);
            Assert.Equal(0, factory.CheckCalls);
            Assert.Equal(0, factory.ModelCalls);

            await window.ViewModel!.ToggleChatCommand.Execute().ToTask();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.True(view.IsEffectivelyVisible);
            var selector = view.FindControl<ComboBox>("ChatProviderSelector")!;
            selector.SelectedItem = chat.Providers.Single(choice => choice.Id == providerId);
            var lanToggle = view.FindControl<CheckBox>("ChatPrivateLanToggle")!;
            lanToggle.IsChecked = true;
            var target = view.FindControl<TextBox>("ChatLanTargetAddress")!;
            target.Text = "https://192.168.1.22:1234/";
            Assert.Equal(0, factory.CreatedProfiles);
            Assert.Equal(0, factory.CheckCalls);
            Assert.Equal(0, factory.ModelCalls);

            var activate = view.FindControl<Button>("ChatActivateLanTargetButton")!;
            await ((ReactiveCommand<Unit, Unit>)activate.Command!).Execute().ToTask();
            Assert.True(chat.IsLanProfileActive);
            Assert.Equal("https://192.168.1.22:1234/", view.FindControl<TextBlock>("ChatActiveLanTarget")!.Text);
            Assert.Equal(0, factory.CheckCalls);
            Assert.Equal(0, factory.ModelCalls);

            await ((ReactiveCommand<Unit, Unit>)view.FindControl<Button>("ChatCheckConnectionButton")!.Command!).Execute().ToTask();
            await ((ReactiveCommand<Unit, Unit>)view.FindControl<Button>("ChatLoadModelsButton")!.Command!).Execute().ToTask();
            Assert.Equal(1, factory.ProfileInstances.Single().ConnectionCalls);
            Assert.Equal(1, factory.ProfileInstances.Single().ModelCalls);
            Assert.Equal(0, factory.CheckCalls);
            Assert.Equal(0, factory.ModelCalls);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    public async Task ExplicitLanProfileActivationConnectionModelListAndSendStayOnTheChosenSyntheticInstance(string providerId)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ProfiledProviderFactory(providerId);
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher(), manualModelEntry: true);
        vm.IsEnabled = true;
        var view = new LocalChatPanelView { DataContext = vm, Width = 600 };
        var window = new Window { Content = view, Width = 620, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            vm.SelectedProviderId = provider.ProviderId;
            vm.UseExplicitLanProfile = true;
            vm.LanEndpoint = "http://192.168.10.5:11434/";

            Assert.Equal(0, provider.CreatedProfiles);
            Assert.Equal(0, provider.CheckCalls);
            Assert.False(vm.IsLanProfileActive);
            Assert.True(view.FindControl<CheckBox>("ChatLanCleartextAcknowledgement")!.IsVisible);
            Assert.False(await vm.CheckConnectionCommand.CanExecute.FirstAsync().ToTask());
            Assert.False(await vm.LoadModelsCommand.CanExecute.FirstAsync().ToTask());

            var activate = view.FindControl<Button>("ChatActivateLanTargetButton")!;
            await ((ReactiveCommand<Unit, Unit>)activate.Command!).Execute().ToTask();
            Assert.False(vm.IsLanProfileActive);
            Assert.Equal("Ungültiges LAN-Profil. Verwende eine kanonische numerische RFC1918-/ULA-Adresse ohne Pfad; HTTP benötigt die Klartextbestätigung.", vm.StatusText);
            Assert.Equal(0, provider.CreatedProfiles);
            vm.AcknowledgeUnencryptedLan = true;
            await ((ReactiveCommand<Unit, Unit>)activate.Command!).Execute().ToTask();
            Assert.Equal(1, provider.CreatedProfiles);
            Assert.True(vm.IsLanProfileActive);
            Assert.Equal("http://192.168.10.5:11434/", vm.ActiveTargetAddress);
            Assert.Equal("Profil aktiviert. Es wurde noch keine Verbindung hergestellt.", vm.StatusText);
            Assert.Equal(0, provider.CheckCalls);
            var activeProfile = provider.ProfileInstances.Single();
            await ((ReactiveCommand<Unit, Unit>)activate.Command!).Execute().ToTask();
            Assert.Equal(1, provider.CreatedProfiles);
            Assert.Single(provider.ProfileInstances);
            Assert.Same(activeProfile, provider.ProfileInstances.Single());
            Assert.Equal(0, activeProfile.DisposeCalls);
            Assert.False(await vm.ActivatePrivateLanProfileCommand.CanExecute.FirstAsync().ToTask());

            await vm.CheckConnectionCommand.Execute().ToTask();
            Assert.Equal(1, provider.ProfileInstances.Single().ConnectionCalls);
            await vm.LoadModelsCommand.Execute().ToTask();
            Assert.Equal(1, provider.ProfileInstances.Single().ModelCalls);
            vm.SelectedModel = vm.Models.Single();
            vm.Prompt = "synthetic prompt";
            await vm.SendCommand.Execute().ToTask();

            Assert.Equal(1, provider.ProfileInstances.Single().StreamCalls);
            Assert.Equal("synthetic prompt", provider.ProfileInstances.Single().LastPrompt);
            Assert.Equal(0, provider.StreamCalls);
            Assert.Equal(0, provider.ModelCalls);
            Assert.Equal("synthetic response", vm.Response);
            Assert.Equal("http://192.168.10.5:11434/", view.FindControl<TextBlock>("ChatActiveLanTarget")!.Text);
            vm.Language = UiLanguage.English;
            Assert.Equal("Use an explicit private LAN server", vm.Labels.UsePrivateLan);
            Assert.Contains("private IP proves neither local inference", vm.Labels.Notice);
        }
        finally { window.Close(); Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded); }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task EditingOrClosingAnActiveLanProfileCancelsDrainsAndDisposesItsOwnInstance()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ProfiledProviderFactory { HoldProfileStreams = true };
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher(), manualModelEntry: true);
        vm.IsEnabled = true;
        vm.SelectedProviderId = provider.ProviderId;
        vm.UseExplicitLanProfile = true;
        vm.LanEndpoint = "http://192.168.10.2:11434/";
        vm.AcknowledgeUnencryptedLan = true;
        await vm.ActivatePrivateLanProfileCommand.Execute().ToTask();
        await vm.LoadModelsCommand.Execute().ToTask();
        vm.SelectedModel = vm.Models.Single();
        vm.Prompt = "synthetic prompt";

        var send = vm.SendCommand.Execute().ToTask();
        var profile = provider.ProfileInstances.Single();
        await profile.StreamEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.LanEndpoint = "https://[fd12:3456:789a::6]:1234/";
        Assert.False(vm.IsLanProfileActive);
        Assert.False(await vm.SendCommand.CanExecute.FirstAsync().ToTask());
        Assert.Equal(0, profile.DisposeCalls);
        await send.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, profile.DisposeCalls);
        Assert.Equal(string.Empty, vm.Response);

        await vm.ActivatePrivateLanProfileCommand.Execute().ToTask();
        var replacement = provider.ProfileInstances.Last();
        Assert.NotSame(profile, replacement);
        Assert.Equal("https://[fd12:3456:789a::6]:1234/", vm.ActiveTargetAddress);
        vm.Dispose();
        Assert.Equal(1, replacement.DisposeCalls);
    }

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
            Assert.Equal("Erst der bewusste Klick auf „Nachricht senden“ übergibt den eingegebenen Text an das ausgewählte Ziel. Eine private IP beweist weder lokale Inferenz noch Serverprotokolle oder nachgelagerte Datenweitergabe.", vm.Labels.Notice);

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
            Assert.Equal("Response completed.", vm.StatusText);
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
        Assert.True(vm.IsBusy);
        Assert.Equal("Abbruch läuft; der Anbieter beendet den Vorgang noch …", vm.StatusText);
        Assert.Equal(string.Empty, vm.Response);
        Assert.False(await vm.SendCommand.CanExecute.FirstAsync().ToTask());
        await vm.SendCommand.Execute().ToTask();
        Assert.Equal(1, provider.StreamCalls);
        vm.Language = UiLanguage.English;
        Assert.Equal("Cancellation requested; waiting for the provider to stop …", vm.StatusText);
        Assert.True(vm.IsBusy);

        provider.HoldStream = false;
        provider.Release.TrySetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(string.Empty, vm.Response);
        Assert.Equal("Request cancelled.", vm.StatusText);
        Assert.False(vm.IsBusy);
        Assert.Equal(1, provider.StreamCalls);

        vm.Language = UiLanguage.Deutsch;
        await vm.SendCommand.Execute().ToTask();
        Assert.Equal(2, provider.StreamCalls);
        Assert.Equal("plain <a>text</a> https://example.invalid", vm.Response);
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ModelLoadingOwnsTheSingleOperationSlotAndRepeatedTriggersDoNotStartMoreWork()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new FakeProvider();
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher());
        vm.SelectedProviderId = "synthetic";
        await vm.LoadModelsCommand.Execute().ToTask();
        vm.SelectedModel = vm.Models.Single();
        vm.Prompt = "one prompt";
        provider.HoldModelList = true;

        var load = vm.LoadModelsCommand.Execute().ToTask();
        await provider.HeldListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsBusy);
        Assert.False(await vm.SendCommand.CanExecute.FirstAsync().ToTask());
        await vm.SendCommand.Execute().ToTask();
        await vm.LoadModelsCommand.Execute().ToTask();
        Assert.Equal(0, provider.StreamCalls);
        Assert.Equal(2, provider.ModelCalls);
        Assert.Equal("Modelle werden geladen …", vm.StatusText);

        provider.HoldModelList = false;
        provider.ReleaseList.TrySetResult();
        await load.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsBusy);
        Assert.Equal("Modelle geladen; es wurde keine Promptanfrage gesendet.", vm.StatusText);
        vm.SelectedModel = vm.Models.Single();
        await vm.SendCommand.Execute().ToTask();
        Assert.Equal(1, provider.StreamCalls);
        Assert.Equal("Antwort abgeschlossen.", vm.StatusText);
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleStreamCannotPublishAfterProviderChangeOrPanelDeactivation(bool deactivate)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new FakeProvider { HoldStream = true };
        var alternate = new FakeProvider("alternate");
        var catalog = new TextModelProviderCatalog([provider, alternate]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher());
        vm.SelectedProviderId = "synthetic";
        await vm.LoadModelsCommand.Execute().ToTask();
        vm.SelectedModel = vm.Models.Single();
        vm.Prompt = "will become stale";

        Task? run = null;
        Exception? testFailure = null;
        try
        {
            run = vm.SendCommand.Execute().ToTask();
            await provider.StreamEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("plain ", vm.Response);
            if (deactivate) vm.IsEnabled = false;
            else vm.SelectedProviderId = "alternate";
            Assert.Equal(string.Empty, vm.Response);
            Assert.True(vm.IsBusy);
            Assert.False(await vm.SendCommand.CanExecute.FirstAsync().ToTask());

            provider.HoldStream = false;
            provider.Release.TrySetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(string.Empty, vm.Response);
            Assert.Equal("Anfrage abgebrochen.", vm.StatusText);
            Assert.False(vm.IsBusy);

            vm.IsEnabled = true;
            if (!deactivate) vm.SelectedProviderId = "synthetic";
            await vm.LoadModelsCommand.Execute().ToTask();
            vm.SelectedModel = vm.Models.Single();
            vm.Prompt = "explicit retry";
            await vm.SendCommand.Execute().ToTask();
            Assert.Equal("Antwort abgeschlossen.", vm.StatusText);
            Assert.Equal("plain <a>text</a> https://example.invalid", vm.Response);
        }
        catch (Exception error)
        {
            testFailure = error;
            throw;
        }
        finally
        {
            provider.HoldStream = false;
            provider.Release.TrySetResult();
            if (run is not null)
            {
                try { await run.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch when (testFailure is not null) { }
            }
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task DisposeClosesAdmissionButRetainsBusyUntilTheAdapterDrains()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new FakeProvider { HoldStream = true };
        var catalog = new TextModelProviderCatalog([provider]);
        var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new TestDispatcher());
        vm.SelectedProviderId = "synthetic";
        await vm.LoadModelsCommand.Execute().ToTask();
        vm.SelectedModel = vm.Models.Single();
        vm.Prompt = "dispose while running";

        var run = vm.SendCommand.Execute().ToTask();
        await provider.StreamEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.Dispose();
        Assert.True(vm.IsBusy);
        await vm.SendCommand.Execute().ToTask();
        Assert.Equal(1, provider.StreamCalls);

        provider.HoldStream = false;
        provider.Release.TrySetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsBusy);
        Assert.Equal(string.Empty, vm.Response);
        Assert.Equal("Anfrage abgebrochen.", vm.StatusText);
        await vm.SendCommand.Execute().ToTask();
        Assert.Equal(1, provider.StreamCalls);
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task FailedCompletionDispatchAndPostReconcileOnlyWhenThePanelIsActuallyReattached()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var dispatcher = new RecoverableDispatcher();
        var provider = new FakeProvider { HoldCompletion = true };
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, dispatcher);
        var wrongThreadNotifications = 0;
        vm.PropertyChanged += (_, _) =>
        {
            if (!Dispatcher.UIThread.CheckAccess()) Interlocked.Increment(ref wrongThreadNotifications);
        };
        var view = new LocalChatPanelView { DataContext = vm, Width = 600 };
        var window = new Window { Content = view, Width = 620, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            await dispatcher.InvokeAsync(() => vm.SelectedProviderId = "synthetic");
            await vm.LoadModelsCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            await dispatcher.InvokeAsync(() =>
            {
                vm.SelectedModel = vm.Models.Single();
                vm.Prompt = "dispatcher recovery";
            });

            var send = vm.SendCommand.Execute().ToTask();
            await provider.CompletionEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.IsBusy);
            Assert.False(await vm.SendCommand.CanExecute.FirstAsync().ToTask());
            await vm.SendCommand.Execute().ToTask();
            Assert.Equal(1, provider.StreamCalls);
            dispatcher.FailNextInvoke();
            dispatcher.FailNextPost();
            dispatcher.OnFailedPost = () =>
            {
                window.Content = null;
                Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
                window.Content = view;
                Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
            };
            provider.ReleaseCompletion.TrySetResult();
            await send.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(1, dispatcher.FailedInvokeCount);
            Assert.Equal(1, dispatcher.FailedPostCount);
            Assert.False(vm.IsBusy, "Reattachment during the failed-post handoff reconciles the already published terminal snapshot.");
            Assert.False(vm.IsPresentationSynchronizationPending);
            Assert.Equal(1, provider.StreamCalls);

            Assert.Same(view, window.Content);
            Assert.False(vm.IsBusy);
            Assert.Equal("Anfrage abgebrochen.", vm.StatusText);
            Assert.Equal(string.Empty, vm.Response);
            Assert.False(vm.IsPresentationSynchronizationPending);
            Assert.Equal(0, wrongThreadNotifications);
            Assert.True(await vm.SendCommand.CanExecute.FirstAsync(canExecute => canExecute).ToTask().WaitAsync(TimeSpan.FromSeconds(5)));
            await vm.SendCommand.Execute().ToTask();
            Assert.Equal(2, provider.StreamCalls);
        }
        finally
        {
            provider.ReleaseCompletion.TrySetResult();
            window.Close();
            Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    private sealed class TestDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class RecoverableDispatcher : IUiDispatcher
    {
        private int _failInvoke;
        private int _failPost;
        private int _failedInvokeCount;
        private int _failedPostCount;
        public Action? OnFailedPost { get; set; }
        public int FailedInvokeCount => Volatile.Read(ref _failedInvokeCount);
        public int FailedPostCount => Volatile.Read(ref _failedPostCount);
        public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();
        public void FailNextInvoke() => Interlocked.Exchange(ref _failInvoke, 1);
        public void FailNextPost() => Interlocked.Exchange(ref _failPost, 1);
        public void Post(Action action)
        {
            if (Interlocked.Exchange(ref _failPost, 0) != 0)
            {
                Interlocked.Increment(ref _failedPostCount);
                var onFailedPost = OnFailedPost;
                if (onFailedPost is not null)
                {
                    if (CheckAccess()) onFailedPost();
                    else Dispatcher.UIThread.InvokeAsync(onFailedPost).GetTask().GetAwaiter().GetResult();
                }
                throw new InvalidOperationException("Synthetic dispatcher post failure.");
            }
            Dispatcher.UIThread.Post(action);
        }
        public Task InvokeAsync(Action action)
        {
            if (Interlocked.Exchange(ref _failInvoke, 0) != 0)
            {
                Interlocked.Increment(ref _failedInvokeCount);
                throw new InvalidOperationException("Synthetic dispatcher invoke failure.");
            }
            return CheckAccess() ? RunInline(action) : Dispatcher.UIThread.InvokeAsync(action).GetTask();
        }
        public Task<T> InvokeAsync<T>(Func<T> action)
        {
            if (Interlocked.Exchange(ref _failInvoke, 0) != 0)
            {
                Interlocked.Increment(ref _failedInvokeCount);
                throw new InvalidOperationException("Synthetic dispatcher invoke failure.");
            }
            return CheckAccess() ? Task.FromResult(action()) : Dispatcher.UIThread.InvokeAsync(action).GetTask();
        }
        private static Task RunInline(Action action) { action(); return Task.CompletedTask; }
    }

    private sealed class ProfiledProviderFactory(string providerId = "ollama") : ITextModelProvider, IPrivateLanTextModelProviderFactory
    {
        public string ProviderId => providerId;
        public int CheckCalls { get; private set; }
        public int ModelCalls { get; private set; }
        public int StreamCalls { get; private set; }
        public string? LastPrompt { get; private set; }
        public int CreatedProfiles { get; private set; }
        public bool HoldProfileStreams { get; set; }
        public List<ProfileInstance> ProfileInstances { get; } = [];

        public ITextModelProvider CreatePrivateLanProvider(Uri baseAddress, bool acknowledgeUnencryptedHttp)
        {
            if (baseAddress.Scheme == Uri.UriSchemeHttp && !acknowledgeUnencryptedHttp)
                throw new ArgumentException("Synthetic cleartext consent missing.", nameof(acknowledgeUnencryptedHttp));
            CreatedProfiles++;
            var profile = new ProfileInstance(providerId, baseAddress, HoldProfileStreams);
            ProfileInstances.Add(profile);
            return profile;
        }

        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            CheckCalls++;
            return Task.FromResult(new TextModelProviderStatus(true, 0));
        }

        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
        {
            ModelCalls++;
            return Task.FromResult<IReadOnlyList<TextModel>>([new("model-x", "Synthetic model")]);
        }

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            StreamCalls++;
            LastPrompt = prompt;
            await Task.Yield();
            yield return new TextModelTextDelta("default provider response");
            yield return new TextModelStreamCompleted();
        }

        internal sealed class ProfileInstance(string providerId, Uri target, bool holdStream) : ITextModelProvider, IDisposable
        {
            public Uri Target { get; } = target;
            public string ProviderId => providerId;
            public int ConnectionCalls { get; private set; }
            public int ModelCalls { get; private set; }
            public int StreamCalls { get; private set; }
            public int DisposeCalls { get; private set; }
            public string? LastPrompt { get; private set; }
            public TaskCompletionSource StreamEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
            {
                ConnectionCalls++;
                return Task.FromResult(new TextModelProviderStatus(true, 1));
            }

            public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
            {
                ModelCalls++;
                return Task.FromResult<IReadOnlyList<TextModel>>([new("lan-model", "Synthetic LAN model")]);
            }

            public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
                [EnumeratorCancellation] CancellationToken cancellationToken)
            {
                StreamCalls++;
                LastPrompt = prompt;
                StreamEntered.TrySetResult();
                if (holdStream) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                yield return new TextModelTextDelta("synthetic response");
                yield return new TextModelStreamCompleted();
            }

            public void Dispose() => DisposeCalls++;
        }
    }

    private sealed class FakeProvider : ITextModelProvider
    {
        public FakeProvider(string providerId = "synthetic") => ProviderId = providerId;
        public bool HoldStream { get; set; }
        public bool HoldModelList { get; set; }
        public bool HoldCompletion { get; init; }
        public TaskCompletionSource StreamEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource HeldListEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CompletionEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int StreamCalls { get; private set; }
        public int ModelCalls { get; private set; }
        public string? LastPrompt { get; private set; }
        public string ProviderId { get; }
        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) => Task.FromResult(new TextModelProviderStatus(true, 1));
        public async Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
        {
            ModelCalls++;
            if (HoldModelList) { HeldListEntered.TrySetResult(); await ReleaseList.Task; }
            return [new("model-x", "Synthetic model")];
        }
        public TaskCompletionSource ReleaseList { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            StreamCalls++; LastPrompt = prompt;
            await Task.Yield();
            yield return new TextModelTextDelta("plain ");
            StreamEntered.TrySetResult();
            if (HoldStream) await Release.Task;
            yield return new TextModelTextDelta("<a>text</a> https://example.invalid");
            if (HoldCompletion) { CompletionEntered.TrySetResult(); await ReleaseCompletion.Task; }
            yield return new TextModelStreamCompleted();
        }
    }
}
