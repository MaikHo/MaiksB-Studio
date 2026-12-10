using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using System.Reactive;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LocalModelProviderHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ProductionCompositionReachesTheLocalProviderPanelWithoutStartingRequests()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider();
        var window = services.GetRequiredService<MainWindow>();
        try
        {
            window.Show();
            Layout(window);
            var toggle = window.FindControl<Button>("LocalProviderToggle")!;
            var panel = window.FindControl<Border>("LocalProviderPanel")!;
            var viewModel = window.ViewModel!.LocalProviders!;

            Assert.True(toggle.IsVisible);
            Assert.True(toggle.IsTabStop);
            Assert.Equal("Lokalen Anbieter auswählen", AutomationProperties.GetName(toggle));
            Assert.Equal(LocalModelProviderPresentationState.NotChecked, viewModel.State);
            Assert.Null(viewModel.SelectedProviderId);
            PressEnterOnFocusedButton(window, toggle);
            Layout(window);
            Assert.True(window.ViewModel!.IsLocalProviderPanelOpen);
            Assert.True(panel.IsVisible);
            var localProviderView = window.FindControl<LocalModelProviderView>("LocalProviderView")!;
            Assert.True(localProviderView.IsVisible);
            Assert.True(panel.Bounds.Width > 0);
            Assert.True(panel.Bounds.Height > 0);
            Assert.Same(viewModel, localProviderView.DataContext);
            Assert.Equal("Lokale Modelle", Assert.IsType<TextBlock>(toggle.Content).Text);
            Assert.Equal(LocalModelProviderPresentationState.NotChecked, viewModel.State);
            Assert.Null(viewModel.SelectedProviderId);

            await ExecuteBoundCommandAsync(window.FindControl<Button>("LanguageButton")!);
            await WaitForLanguageAsync(viewModel, UiLanguage.English);
            Assert.Equal(UiLanguage.English, viewModel.Language);
            Assert.Equal("Choose a local provider", AutomationProperties.GetName(toggle));
            Assert.Equal(LocalModelProviderPresentationState.NotChecked, viewModel.State);
            await ExecuteBoundCommandAsync(window.FindControl<Button>("LanguageButton")!);
            await WaitForLanguageAsync(viewModel, UiLanguage.Deutsch);
            Assert.Equal(UiLanguage.Deutsch, viewModel.Language);
            Assert.Equal(LocalModelProviderPresentationState.NotChecked, viewModel.State);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task MainWindowExposesExplicitLocalProviderActionsAndCancelsWhenPanelCloses()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var modules = WorkspaceViewModelFixture.Create();
        var provider = new ControlledProvider();
        var viewModel = new LocalModelProviderViewModel(new TextModelProviderCatalog([provider]));
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager, viewModel)
        {
            Width = 900,
            Height = 620
        };
        try
        {
            window.Show();
            Layout(window);

            var toggle = window.FindControl<Button>("LocalProviderToggle")!;
            var panel = window.FindControl<Border>("LocalProviderPanel")!;
            var windowLanguage = window.FindControl<Button>("LanguageButton")!;
            Assert.True(toggle.IsVisible);
            Assert.False(panel.IsVisible);
            Assert.Equal(LocalModelProviderPresentationState.NotChecked, viewModel.State);
            Assert.Equal(0, provider.ConnectionCalls + provider.ModelCalls + provider.StreamCalls);

            PressEnterOnFocusedButton(window, toggle);
            Layout(window);
            Assert.True(window.ViewModel!.IsLocalProviderPanelOpen);
            Assert.True(panel.IsVisible);
            var view = window.FindControl<LocalModelProviderView>("LocalProviderView")!;
            Assert.True(view.IsVisible);
            Assert.True(panel.Bounds.Width > 0);
            Assert.True(panel.Bounds.Height > 0);
            var providerSelector = view.FindControl<ComboBox>("ProviderSelector")!;
            var checkButton = view.FindControl<Button>("CheckConnectionButton")!;
            var loadButton = view.FindControl<Button>("LoadModelsButton")!;
            var modelSelector = view.FindControl<ComboBox>("ModelSelector")!;
            var streamButton = view.FindControl<Button>("ProbeTextStreamButton")!;
            var status = view.FindControl<TextBlock>("ProviderStatus")!;
            Assert.Equal("Noch nicht geprüft.", status.Text);

            providerSelector.SelectedItem = Assert.Single(viewModel.Providers);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await ExecuteBoundCommandAsync(windowLanguage);
            Assert.Equal(UiLanguage.English, modules.Workspace.Language);
            await WaitForLanguageAsync(viewModel, UiLanguage.English);
            await WaitForTextAsync(status, "Not checked yet.");
            await ExecuteBoundCommandAsync(windowLanguage);
            Assert.Equal(UiLanguage.Deutsch, modules.Workspace.Language);
            await WaitForLanguageAsync(viewModel, UiLanguage.Deutsch);
            await WaitForTextAsync(status, "Noch nicht geprüft.");
            Assert.Equal("Lokale Modelle", Assert.IsType<TextBlock>(toggle.Content).Text);
            Assert.Equal("Noch nicht geprüft.", status.Text);
            Assert.Equal(0, provider.ConnectionCalls + provider.ModelCalls + provider.StreamCalls);

            await ExecuteBoundCommandAsync(checkButton);
            await WaitForStateAsync(viewModel, LocalModelProviderPresentationState.Connected);
            Assert.Equal(1, provider.ConnectionCalls);
            await ExecuteBoundCommandAsync(loadButton);
            await WaitForStateAsync(viewModel, LocalModelProviderPresentationState.ModelsAvailable);
            Assert.Equal(1, provider.ModelCalls);
            modelSelector.SelectedItem = Assert.Single(viewModel.Models);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            Assert.Equal(0, provider.StreamCalls);
            await ExecuteBoundCommandAsync(streamButton);
            await WaitForStateAsync(viewModel, LocalModelProviderPresentationState.StreamSucceeded);
            Assert.Equal(1, provider.StreamCalls);
            Assert.Equal("Reply with one short word: ready.", provider.LastPrompt);

            provider.BlockConnection = true;
            var pendingCheck = ((ReactiveCommand<Unit, Unit>)checkButton.Command!).Execute().ToTask();
            await provider.BlockedConnectionStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            PressEnterOnFocusedButton(window, toggle);
            await provider.BlockedConnectionCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await pendingCheck.WaitAsync(TimeSpan.FromSeconds(2));
            await WaitForStateAsync(viewModel, LocalModelProviderPresentationState.Cancelled);
            Assert.False(panel.IsVisible);
            Assert.False(viewModel.IsBusy);
            Assert.Equal(LocalModelProviderPresentationState.Cancelled, viewModel.State);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task OpeningSetupClosesTheSharedProviderOverlayAndCancelsItsPendingRequest()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var modules = WorkspaceViewModelFixture.Create();
        var provider = new ControlledProvider { BlockConnection = true };
        var localProviders = new LocalModelProviderViewModel(new TextModelProviderCatalog([provider]));
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document,
            modules.SourceManager, localProviders) { Width = 560, Height = 400 };

        try
        {
            window.Show();
            Layout(window);
            var toggle = window.FindControl<Button>("LocalProviderToggle")!;
            var panel = window.FindControl<Border>("LocalProviderPanel")!;
            var setupOverlay = window.FindControl<Border>("SetupOverlay")!;
            var setupEntry = window.FindControl<Button>("SetupEntryButton")!;
            PressEnterOnFocusedButton(window, toggle);
            Assert.True(panel.IsVisible);

            var view = window.FindControl<LocalModelProviderView>("LocalProviderView")!;
            view.FindControl<ComboBox>("ProviderSelector")!.SelectedItem = Assert.Single(localProviders.Providers);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var pendingCheck = ((ReactiveCommand<Unit, Unit>)view.FindControl<Button>("CheckConnectionButton")!.Command!)
                .Execute().ToTask();
            await provider.BlockedConnectionStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

            await ExecuteBoundCommandAsync(setupEntry);
            await provider.BlockedConnectionCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await pendingCheck.WaitAsync(TimeSpan.FromSeconds(2));
            Layout(window);

            Assert.True(setupOverlay.IsVisible);
            Assert.False(panel.IsVisible);
            Assert.Equal(LocalModelProviderPresentationState.Cancelled, localProviders.State);
            Assert.False(modules.Workspace.IsWorkspaceOpen);
            Assert.Empty(modules.SourceManager.Sources);
            Assert.Equal(1, provider.ConnectionCalls);
            Assert.Equal(0, provider.ModelCalls + provider.StreamCalls);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ClosingMainWindowCancelsAnActiveProviderRequest()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var modules = WorkspaceViewModelFixture.Create();
        var provider = new ControlledProvider { BlockConnection = true };
        var viewModel = new LocalModelProviderViewModel(new TextModelProviderCatalog([provider]));
        var window = new MainWindow(modules.Workspace, modules.Search, modules.Document, modules.SourceManager, viewModel);
        try
        {
            window.Show();
            Layout(window);
            var toggle = window.FindControl<Button>("LocalProviderToggle")!;
            PressEnterOnFocusedButton(window, toggle);
            var view = window.FindControl<LocalModelProviderView>("LocalProviderView")!;
            var providerSelector = view.FindControl<ComboBox>("ProviderSelector")!;
            providerSelector.SelectedItem = Assert.Single(viewModel.Providers);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var checkButton = view.FindControl<Button>("CheckConnectionButton")!;
            var pendingCheck = ((ReactiveCommand<Unit, Unit>)checkButton.Command!).Execute().ToTask();
            await provider.BlockedConnectionStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

            window.Close();
            await provider.BlockedConnectionCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await pendingCheck.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(viewModel.IsBusy);
            Assert.Equal(LocalModelProviderPresentationState.Cancelled, viewModel.State);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            await modules.SourceManager.DisposeWatchersAsync();
        }
    }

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

    private static void PressEnterOnFocusedButton(Window window, Button button)
    {
        Layout(window);
        Assert.True(button.Focus(NavigationMethod.Tab, KeyModifiers.None));
        Assert.Same(button, window.FocusManager?.GetFocusedElement());
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private static async Task WaitForStateAsync(LocalModelProviderViewModel viewModel,
        LocalModelProviderPresentationState state)
    {
        if (viewModel.State == state) return;
        await viewModel.WhenAnyValue(owner => owner.State).FirstAsync(value => value == state)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(2));
    }

    private static async Task WaitForLanguageAsync(LocalModelProviderViewModel viewModel, UiLanguage language)
    {
        if (viewModel.Language == language) return;
        await viewModel.WhenAnyValue(owner => owner.Language).FirstAsync(value => value == language)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(2));
    }

    private static async Task WaitForTextAsync(TextBlock textBlock, string text)
    {
        if (textBlock.Text == text) return;
        await textBlock.WhenAnyValue(control => control.Text).FirstAsync(value => value == text)
            .ToTask().WaitAsync(TimeSpan.FromSeconds(2));
    }

    private static void Layout(Window window)
    {
        var size = new Size(window.Width, window.Height);
        window.Measure(size);
        window.Arrange(new Rect(0, 0, size.Width, size.Height));
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
    }

    private static void Click(Window window, Control target)
    {
        Layout(window);
        target.Focus(NavigationMethod.Tab, KeyModifiers.None);
        if (ReferenceEquals(window.FocusManager?.GetFocusedElement(), target))
        {
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        }
        else
        {
            var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Assert.True(point.HasValue);
            window.MouseMove(point!.Value, RawInputModifiers.None);
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        }
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private sealed class ControlledProvider : ITextModelProvider
    {
        public bool BlockConnection { get; set; }
        public TaskCompletionSource BlockedConnectionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource BlockedConnectionCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string ProviderId => "synthetic";
        public int ConnectionCalls { get; private set; }
        public int ModelCalls { get; private set; }
        public int StreamCalls { get; private set; }
        public string? LastModelId { get; private set; }
        public string? LastPrompt { get; private set; }

        public async Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectionCalls++;
            if (BlockConnection)
            {
                BlockedConnectionStarted.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
                catch (OperationCanceledException) { BlockedConnectionCancelled.TrySetResult(); throw; }
            }
            return new TextModelProviderStatus(true, 1);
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
