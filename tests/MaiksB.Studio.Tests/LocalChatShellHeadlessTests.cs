using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Views;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

[Collection("Avalonia headless")]
public sealed class LocalChatShellHeadlessTests
{
    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("complete")]
    [InlineData("error")]
    [InlineData("cancel")]
    [InlineData("panel")]
    [InlineData("window")]
    [InlineData("workspace")]
    public async Task ShellOnlySendsOnExplicitActionAndRejectsLateOutput(string action)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(action == "error");
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            var toggle = window.FindControl<Button>("ChatToggle")!;
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var response = view.FindControl<TextBox>("ChatResponse")!;
            var prompt = view.FindControl<TextBox>("ChatPromptInput")!;
            var model = view.FindControl<TextBox>("ChatModelId")!;
            var selector = view.FindControl<ComboBox>("ChatProviderSelector")!;
            var send = view.FindControl<Button>("ChatSendButton")!;
            Assert.False(window.FindControl<Border>("ChatPanel")!.IsVisible);
            Assert.Equal("Lokaler Chat", toggle.Content);
            Assert.Equal(0, provider.Calls);
            Press(window, window.FindControl<Button>("LanguageButton")!);
            Assert.Equal("Local chat", toggle.Content);
            var first = root.CreateSubdirectory("first").FullName;
            if (action == "workspace")
            {
                await shell.Workspace.OpenWorkspaceAsync(first);
                await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("second").FullName);
            }
            Press(window, toggle);
            Assert.True(view.IsEffectivelyVisible);
            Assert.False(view.FindControl<Button>("ChatLoadModelsButton")!.IsEffectivelyVisible);
            Assert.False(send.IsEffectivelyEnabled);
            selector.SelectedIndex = 0;
            Assert.True(model.IsEffectivelyVisible);
            Assert.Equal("Model ID", model.Watermark);
            model.Text = "synthetic-model";
            prompt.Text = "synthetic prompt";
            Assert.Equal(0, provider.Calls);
            Press(window, send);
            await UntilAsync(() => response.Text == "first");
            Assert.Equal(("synthetic-model", "synthetic prompt"), provider.Input);
            switch (action)
            {
                case "cancel":
                    Press(window, view.FindControl<Button>("ChatCancelButton")!);
                    break;
                case "panel":
                    Press(window, toggle);
                    Assert.False(window.FindControl<Border>("ChatPanel")!.IsVisible);
                    Press(window, toggle);
                    break;
                case "window":
                    window.Close();
                    break;
                case "workspace":
                    var workspace = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
                    workspace.FindControl<ComboBox>("RecentWorkspaceSelector")!.SelectedItem =
                        shell.Workspace.RecentWorkspaces.Single(entry => entry.Root == first);
                    Press(window, workspace.FindControl<Button>("OpenRecentWorkspaceButton")!);
                    await UntilAsync(() => shell.Workspace.WorkspacePath == first);
                    Assert.False(window.FindControl<Border>("ChatPanel")!.IsVisible);
                    Press(window, toggle);
                    break;
            }
            if (action is "panel" or "workspace")
            {
                Assert.True(string.IsNullOrEmpty(prompt.Text));
                Assert.True(string.IsNullOrEmpty(model.Text));
                Assert.Null(selector.SelectedItem);
            }
            if (action is not ("complete" or "error"))
            {
                Assert.True(provider.Token.IsCancellationRequested);
                Assert.Empty(chat.Response);
            }
            provider.Release.TrySetResult();
            await UntilAsync(() => !chat.IsBusy);
            Assert.Equal(1, provider.Calls);
            if (action == "complete") Assert.Equal("first late", response.Text);
            else if (action == "error")
                Assert.Equal("The local provider could not complete the request.",
                    view.FindControl<TextBlock>("ChatStatus")!.Text);
            else Assert.Empty(chat.Response);
        }
        finally
        {
            provider.Release.TrySetResult();
            if (window.IsVisible) window.Close();
            var resources = shell.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
            root.Delete(true);
        }
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!ready()) await Task.Delay(10, timeout.Token);
    }

    private static void Press(Window window, Button button)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        Assert.True(button.IsEffectivelyVisible, button.Name);
        Assert.True(button.Focus(NavigationMethod.Tab, KeyModifiers.None), button.Name);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private sealed class ControlledProvider(bool fail) : ITextModelProvider
    {
        public string ProviderId => "ollama";
        public int Calls { get; private set; }
        public (string, string) Input { get; private set; }
        public CancellationToken Token { get; private set; }
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException();
        }

        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException();
        }

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            Input = (modelId, prompt);
            Token = cancellationToken;
            yield return new TextModelTextDelta("first");
            await Release.Task;
            if (fail) throw new InvalidOperationException("synthetic private detail");
            yield return new TextModelTextDelta(" late");
            yield return new TextModelStreamCompleted();
        }
    }
}
