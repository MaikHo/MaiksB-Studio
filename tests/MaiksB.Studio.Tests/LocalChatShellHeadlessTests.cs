using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.ViewModels;
using System.Reactive.Threading.Tasks;
using MaiksB.Studio.Views;
using MaiksB.Studio.Sources;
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("complete")]
    [InlineData("stale")]
    [InlineData("selection")]
    [InlineData("cancel")]
    [InlineData("revoked")]
    [InlineData("invalid")]
    [InlineData("open-stale")]
    public async Task SelectedContextRequiresExplicitBoundSendAndNeverSavesUnverifiedAnswer(string action)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ContextProvider(action == "invalid");
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            var source = root.CreateSubdirectory("source").FullName;
            var path = Path.Combine(source, "chosen.md");
            await File.WriteAllTextAsync(path, "synthetic marker apples");
            await File.WriteAllTextAsync(Path.Combine(source, "other.md"), "secret unrelated sample");
            await shell.Sources.ImportFolderAsync(source);
            shell.Search.SearchQuery = "synthetic marker";
            await shell.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            var hit = Assert.Single(shell.Search.Results);
            shell.Search.SelectedHit = hit;
            Press(window, window.FindControl<Button>("ChatToggle")!);
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            view.FindControl<ComboBox>("ChatProviderSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ChatModelId")!.Text = "synthetic-model";
            view.FindControl<TextBox>("ChatPromptInput")!.Text = "Question?";
            var contextSend = view.FindControl<Button>("ChatSendContext")!;
            Assert.False(contextSend.IsEffectivelyEnabled);
            Press(window, view.FindControl<Button>("ChatSelectContext")!);
            Assert.True(chat.HasSelectedContext);
            Assert.Contains(hit.RelativePath, chat.SelectedContextDisplay);
            Assert.Contains(hit.Revision, chat.SelectedContextDisplay);
            Assert.Equal(0, provider.Calls);
            if (action == "stale") await File.WriteAllTextAsync(path, "changed marker apples");
            if (action == "selection") shell.Search.SelectedHit = null;
            Press(window, contextSend);
            if (action is "stale" or "selection")
            {
                await UntilAsync(() => !chat.IsBusy);
                Assert.Equal(0, provider.Calls);
                Assert.Empty(chat.Response);
                Assert.Empty(chat.ContextReferences);
                return;
            }
            await UntilAsync(() => provider.Calls == 1);
            Assert.Equal("synthetic-model", provider.ModelId);
            Assert.Contains("synthetic marker apples", provider.Prompt);
            Assert.DoesNotContain("secret unrelated sample", provider.Prompt);
            Assert.Empty(chat.Response); // No unfinished JSON or response text.
            if (action == "cancel") Press(window, view.FindControl<Button>("ChatCancelButton")!);
            if (action == "revoked")
                await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(hit.SourceId);
            provider.Release.TrySetResult();
            await UntilAsync(() => !chat.IsBusy);
            if (action is "complete" or "open-stale")
            {
                Assert.Equal("synthetic answer", chat.Response);
                Assert.Contains(hit.Revision, chat.ContextReferences);
                Assert.Contains(hit.RelativePath, chat.ContextReferences);
                Assert.DoesNotContain("unoffered-key", chat.ContextReferences);
                Assert.False(chat.CanSaveConversation);
                var beforeOpen = shell.Document.SelectedDocument;
                if (action == "open-stale") await File.WriteAllTextAsync(path, "changed after answer");
                Press(window, view.FindControl<Button>("ChatOpenContextReference")!);
                await UntilAsync(() => !chat.IsBusy);
                if (action == "complete")
                {
                    Assert.False(chat.IsEnabled);
                    Assert.Equal("chosen.md", shell.Document.SelectedDocument?.RelativePath);
                }
                else
                {
                    Assert.True(chat.IsEnabled);
                    Assert.Same(beforeOpen, shell.Document.SelectedDocument);
                    Assert.NotEqual("changed after answer", shell.Document.SelectedDocument?.Content);
                }
            }
            else
            {
                Assert.Empty(chat.Response);
                Assert.Empty(chat.ContextReferences);
            }
            Assert.Equal(1, provider.Calls);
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("two")]
    [InlineData("four")]
    [InlineData("change-during")]
    [InlineData("open-stale-first")]
    [InlineData("stale-first")]
    [InlineData("revoke-first")]
    [InlineData("selection-change")]
    [InlineData("cancel")]
    [InlineData("limit")]
    [InlineData("duplicate")]
    [InlineData("clear")]
    public async Task MultipleContextHitsAreExplicitBoundedAndMappedToExactReference(string action)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ContextProvider(false, includeAll: true);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            var first = root.CreateSubdirectory("first").FullName;
            var second = root.CreateSubdirectory("second").FullName;
            await File.WriteAllTextAsync(Path.Combine(first, "one.md"), "shared marker first");
            await File.WriteAllTextAsync(Path.Combine(second, "two.md"), "shared marker second");
            await File.WriteAllTextAsync(Path.Combine(second, "three.md"), "shared marker third unrelated");
            await File.WriteAllTextAsync(Path.Combine(second, "four.md"), "shared marker fourth unrelated");
            await File.WriteAllTextAsync(Path.Combine(second, "five.md"), "shared marker fifth unrelated");
            await shell.Sources.ImportFolderAsync(first);
            await shell.Sources.ImportFolderAsync(second);
            shell.Search.SearchQuery = "shared marker";
            await shell.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(5, shell.Search.Results.Count);
            var one = shell.Search.Results.Single(h => h.RelativePath == "one.md");
            var two = shell.Search.Results.Single(h => h.RelativePath == "two.md");
            shell.Search.SelectedHit = one;
            Press(window, window.FindControl<Button>("ChatToggle")!);
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            view.FindControl<ComboBox>("ChatProviderSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ChatModelId")!.Text = "synthetic-model";
            view.FindControl<TextBox>("ChatPromptInput")!.Text = "Question?";
            Press(window, view.FindControl<Button>("ChatSelectContext")!);
            shell.Search.SelectedHit = two;
            Press(window, view.FindControl<Button>("ChatAddContext")!);
            Assert.Contains(one.Revision, chat.SelectedContextDisplay);
            Assert.Contains(two.Revision, chat.SelectedContextDisplay);
            Assert.Equal(0, provider.Calls);
            if (action == "clear")
            {
                Press(window, view.FindControl<Button>("ChatClearContext")!);
                Assert.False(chat.HasSelectedContext);
                Assert.Equal(0, provider.Calls);
                return;
            }
            if (action == "duplicate")
            {
                Press(window, view.FindControl<Button>("ChatAddContext")!);
                Assert.Equal(1, chat.SelectedContextDisplay.Split(two.Revision, StringSplitOptions.None).Length - 1);
            }
            if (action is "limit" or "four")
            {
                foreach (var name in action == "limit" ? new[] { "three.md", "four.md", "five.md" } : new[] { "three.md", "four.md" })
                {
                    shell.Search.SelectedHit = shell.Search.Results.Single(h => h.RelativePath == name);
                    Press(window, view.FindControl<Button>("ChatAddContext")!);
                }
                Assert.Contains("four.md", chat.SelectedContextDisplay);
                Assert.DoesNotContain("five.md", chat.SelectedContextDisplay);
                Assert.Equal(0, provider.Calls);
                if (action == "limit") return;
            }
            if (action == "stale-first") await File.WriteAllTextAsync(Path.Combine(first, "one.md"), "changed");
            if (action == "selection-change") shell.Search.SelectedHit = null;
            Press(window, view.FindControl<Button>("ChatSendContext")!);
            if (action is "stale-first" or "selection-change")
            {
                await UntilAsync(() => !chat.IsBusy);
                Assert.Equal(0, provider.Calls);
                Assert.Empty(chat.Response);
                return;
            }
            await UntilAsync(() => provider.Calls == 1);
            using (var json = System.Text.Json.JsonDocument.Parse(provider.Prompt!))
                Assert.Equal(action == "four" ? 4 : 2, json.RootElement.GetProperty("sources").GetArrayLength());
            Assert.Contains("shared marker first", provider.Prompt);
            Assert.Contains("shared marker second", provider.Prompt);
            if (action == "four")
            {
                Assert.Contains("shared marker third unrelated", provider.Prompt);
                Assert.Contains("shared marker fourth unrelated", provider.Prompt);
                Assert.DoesNotContain("shared marker fifth unrelated", provider.Prompt);
            }
            else Assert.DoesNotContain("unrelated", provider.Prompt);
            if (action == "revoke-first") await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(one.SourceId);
            if (action == "cancel") Press(window, view.FindControl<Button>("ChatCancelButton")!);
            if (action == "change-during") shell.Search.SelectedHit = null;
            provider.Release.TrySetResult();
            await UntilAsync(() => !chat.IsBusy);
            if (action is "two" or "duplicate" or "open-stale-first" or "four")
            {
                Assert.Equal("synthetic answer", chat.Response);
                Assert.Equal(action == "four" ? 4 : 2, chat.ContextReferenceChoices.Count);
                Assert.False(chat.HasMappedContextReference); // no implicit choice for multiple references
                Assert.Contains(one.Revision, chat.ContextReferences);
                Assert.Contains(two.Revision, chat.ContextReferences);
                Assert.False(chat.CanSaveConversation);
                var selector = view.FindControl<ComboBox>("ChatContextReferenceSelector")!;
                selector.SelectedItem = chat.ContextReferenceChoices.Single(c => c.Provenance.RelativePath == "one.md");
                Assert.True(chat.HasMappedContextReference);
                Assert.Equal(action == "four" ? "four.md" : two.RelativePath, shell.Search.SelectedHit?.RelativePath); // mapped reference is independent of anchor
                var beforeOpen = shell.Document.SelectedDocument;
                if (action == "open-stale-first") await File.WriteAllTextAsync(Path.Combine(first, "one.md"), "changed after answer");
                Press(window, view.FindControl<Button>("ChatOpenContextReference")!);
                await UntilAsync(() => !chat.IsBusy);
                if (action == "open-stale-first")
                {
                    Assert.Same(beforeOpen, shell.Document.SelectedDocument);
                    Assert.True(chat.IsEnabled);
                }
                else
                {
                    Assert.Equal("one.md", shell.Document.SelectedDocument?.RelativePath);
                    Assert.False(chat.IsEnabled);
                }
            }
            else
            {
                Assert.Empty(chat.Response);
                Assert.Empty(chat.ContextReferenceChoices);
            }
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

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData("gap")]
    [InlineData("gap-one")]
    [InlineData("contradiction")]
    [InlineData("stale")]
    [InlineData("revoke")]
    [InlineData("cancel")]
    [InlineData("prompt-cleared")]
    [InlineData("selection-change")]
    [InlineData("clear")]
    [InlineData("one-source")]
    [InlineData("lan")]
    public async Task EvidenceReviewUsesOnlyExplicitContextAndRemainsUnverified(string action)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ContextProvider(false, includeAll: true);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("workspace").FullName);
            var first = root.CreateSubdirectory("first").FullName;
            var second = root.CreateSubdirectory("second").FullName;
            var firstPath = Path.Combine(first, "one.md");
            await File.WriteAllTextAsync(firstPath, "test marker apples");
            await File.WriteAllTextAsync(Path.Combine(second, "two.md"), "test marker pears");
            await File.WriteAllTextAsync(Path.Combine(second, "unselected.md"), "test marker unrelated private sample");
            await shell.Sources.ImportFolderAsync(first);
            await shell.Sources.ImportFolderAsync(second);
            shell.Search.SearchQuery = "test marker";
            await shell.Search.SearchCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(10));
            var one = shell.Search.Results.Single(h => h.RelativePath == "one.md");
            var two = shell.Search.Results.Single(h => h.RelativePath == "two.md");
            shell.Search.SelectedHit = one;
            Press(window, window.FindControl<Button>("ChatToggle")!);
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            Button ButtonFor(string name) => view.FindControl<Button>(name)!;
            var gap = ButtonFor("ChatPrepareGapReview");
            var contradiction = ButtonFor("ChatPrepareContradictionReview");
            var send = ButtonFor("ChatSendButton");
            var sendContext = ButtonFor("ChatSendContext");
            var prompt = view.FindControl<TextBox>("ChatPromptInput")!;
            Assert.False(gap.IsEffectivelyEnabled);
            view.FindControl<ComboBox>("ChatProviderSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ChatModelId")!.Text = "synthetic-model";
            Press(window, ButtonFor("ChatSelectContext"));
            Assert.True(gap.IsEffectivelyEnabled);
            Assert.False(contradiction.IsEffectivelyEnabled);
            await chat.PrepareContradictionReviewCommand.Execute().ToTask();
            Assert.Empty(chat.Prompt);
            Assert.Equal(0, provider.Calls);
            if (action != "gap-one")
            {
                shell.Search.SelectedHit = two;
                Press(window, ButtonFor("ChatAddContext"));
                Assert.True(contradiction.IsEffectivelyEnabled);
            }
            prompt.Text = "Keep my question";
            Assert.False(contradiction.IsEffectivelyEnabled);
            await chat.PrepareContradictionReviewCommand.Execute().ToTask();
            Assert.Equal("Keep my question", chat.Prompt);
            prompt.Text = string.Empty;
            if (action is "gap" or "gap-one")
            {
                Assert.Equal("KI-Frage: Wissenslücken", gap.Content);
                Press(window, gap);
                Assert.Contains("Wissenslücken", chat.Prompt);
            }
            else
            {
                Press(window, window.FindControl<Button>("LanguageButton")!);
                Assert.Equal("AI question: contradictions", contradiction.Content);
                Press(window, contradiction);
                Assert.Contains("possible substantive contradictions", chat.Prompt);
            }
            Assert.True(chat.IsEvidenceReviewPrepared);
            Assert.True(view.FindControl<TextBlock>("ChatReviewPreparedNotice")!.IsEffectivelyVisible);
            Assert.False(send.IsEffectivelyEnabled);
            Assert.True(sendContext.IsEffectivelyEnabled);
            Assert.Equal(0, provider.Calls);
            await chat.SendCommand.Execute().ToTask();
            Assert.Equal(0, provider.Calls);
            prompt.Text = chat.Prompt + "\nUser follow-up";
            Assert.True(chat.IsEvidenceReviewPrepared);
            if (action == "clear")
            {
                prompt.Text = string.Empty;
                Assert.False(chat.IsEvidenceReviewPrepared);
                Assert.Empty(chat.Response);
                Assert.Equal(0, provider.Calls);
                return;
            }
            if (action == "one-source")
            {
                Press(window, ButtonFor("ChatSelectContext"));
                Assert.False(sendContext.IsEffectivelyEnabled);
                await chat.SendWithContextCommand.Execute().ToTask();
                Assert.Equal(0, provider.Calls);
                Assert.Empty(chat.Response);
                return;
            }
            if (action == "lan")
            {
                chat.UseExplicitLanProfile = true;
                Assert.False(sendContext.IsEffectivelyEnabled);
                Assert.False(send.IsEffectivelyEnabled);
                await chat.SendWithContextCommand.Execute().ToTask();
                Assert.Equal(0, provider.Calls);
                return;
            }
            if (action == "stale") await File.WriteAllTextAsync(firstPath, "new revision");
            Press(window, sendContext);
            if (action == "stale")
            {
                await UntilAsync(() => !chat.IsBusy);
                Assert.Equal(0, provider.Calls);
                Assert.Empty(chat.Response);
                return;
            }
            await UntilAsync(() => provider.Calls == 1);
            using (var json = System.Text.Json.JsonDocument.Parse(provider.Prompt!))
            {
                Assert.Equal(chat.Prompt, json.RootElement.GetProperty("question").GetString());
                Assert.Equal(action == "gap-one" ? 1 : 2, json.RootElement.GetProperty("sources").GetArrayLength());
            }
            Assert.Contains("test marker apples", provider.Prompt);
            if (action == "gap-one") Assert.DoesNotContain("test marker pears", provider.Prompt);
            else Assert.Contains("test marker pears", provider.Prompt);
            Assert.DoesNotContain("unrelated private sample", provider.Prompt);
            if (action == "revoke") await shell.Presentation.CaptureOwner().Session!.DisableSourceAsync(one.SourceId);
            if (action == "cancel") Press(window, ButtonFor("ChatCancelButton"));
            if (action == "prompt-cleared")
            {
                var oldPrompt = chat.Prompt;
                prompt.Text = string.Empty;
                Assert.False(chat.IsEvidenceReviewPrepared);
                prompt.Text = oldPrompt;
            }
            if (action == "selection-change") shell.Search.SelectedHit = null;
            provider.Release.TrySetResult();
            await UntilAsync(() => !chat.IsBusy);
            if (action is "gap" or "gap-one" or "contradiction")
            {
                Assert.Equal("synthetic answer", chat.Response);
                Assert.Contains(action is "gap" or "gap-one" ? "fachlich ungeprüft" : "content unverified", chat.StatusText);
                Assert.Equal(action == "gap-one" ? 1 : 2, chat.ContextReferenceChoices.Count);
                Assert.False(chat.CanSaveConversation);
                prompt.Text = string.Empty;
                Assert.Empty(chat.Response);
                Assert.Empty(chat.ContextReferenceChoices);
                Assert.False(chat.IsEvidenceReviewPrepared);
            }
            else
            {
                Assert.Empty(chat.Response);
                Assert.Empty(chat.ContextReferenceChoices);
            }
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

    private sealed class ContextProvider(bool invalid, bool includeAll = false) : ITextModelProvider
    {
        public string ProviderId => "ollama";
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public string? ModelId { get; private set; }
        public string? Prompt { get; private set; }
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            ModelId = modelId;
            Prompt = prompt;
            // Publish readiness only after the test-observed metadata is visible.
            Interlocked.Increment(ref _calls);
            using var json = System.Text.Json.JsonDocument.Parse(prompt);
            var keys = json.RootElement.GetProperty("sources").EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToArray();
            var referenceKeys = includeAll ? keys : new[] { keys[0], "unoffered-key" };
            await Release.Task; // Even a late provider response must not reappear after cancellation.
            yield return new TextModelTextDelta(invalid ? "invalid" : System.Text.Json.JsonSerializer.Serialize(
                new { answer = "synthetic answer", references = referenceKeys }));
            yield return new TextModelStreamCompleted();
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ShellExportsOnlyOnRequestAndDeletesOnlyTheConfirmedConversation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        var operations = new ConversationOperations();
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("first").FullName);
            var session = shell.Presentation.CaptureOwner().Session!;
            var workspace = WorkspaceId.Parse(session.Id);
            var store = session.Conversations;
            var first = (await operations.SaveAsync(workspace, store,
                [new(ConversationSpeaker.User, "one"), new(ConversationSpeaker.Assistant, "first")])).Conversation!;
            var other = (await operations.SaveAsync(workspace, store,
                [new(ConversationSpeaker.User, "two"), new(ConversationSpeaker.Assistant, "second")])).Conversation!;

            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var id = view.FindControl<TextBox>("ChatConversationId")!;
            var json = view.FindControl<TextBox>("ChatJson")!;
            Button ButtonFor(string name) => view.FindControl<Button>(name)!;
            Press(window, window.FindControl<Button>("ChatToggle")!);
            id.Text = first.Id;
            Assert.False(ButtonFor("ChatDelete").IsEffectivelyVisible);
            await chat.ConfirmDeleteCommand.Execute().ToTask();
            Assert.Equal(first.ToStorageJson(), await store.GetConversationJsonAsync(first.Id));
            Press(window, ButtonFor("ChatOpen"));
            await UntilAsync(() => chat.HasTranscript);
            Assert.False(chat.HasExport);
            Assert.Equal("JSON anzeigen", ButtonFor("ChatExport").Content);
            Press(window, ButtonFor("ChatExport"));
            await UntilAsync(() => chat.HasExport);
            Assert.True(json.IsReadOnly);
            Assert.Equal(first.ToStorageJson(), json.Text);
            Assert.True(json.Focus(NavigationMethod.Tab));
            json.SelectAll();
            Assert.Equal(first.ToStorageJson(), json.SelectedText);
            Press(window, ButtonFor("ChatDelete"));
            Assert.True(chat.IsConfirmingDelete);
            Assert.Equal("Jetzt löschen", ButtonFor("ChatConfirmDelete").Content);
            Assert.Equal(first.ToStorageJson(), await store.GetConversationJsonAsync(first.Id));
            Press(window, ButtonFor("ChatKeep"));
            Assert.False(chat.IsConfirmingDelete);
            Assert.True(chat.HasTranscript);
            Assert.Equal(first.ToStorageJson(), await store.GetConversationJsonAsync(first.Id));
            chat.Language = Localization.UiLanguage.English;
            Assert.Equal("Show JSON", ButtonFor("ChatExport").Content);
            Press(window, ButtonFor("ChatDelete"));
            Assert.Equal("Delete now", ButtonFor("ChatConfirmDelete").Content);
            Press(window, ButtonFor("ChatConfirmDelete"));
            await UntilAsync(() => !chat.IsStorageOperationPending);
            Assert.Equal("Conversation deleted from the current workspace.", chat.StorageStatus);
            Assert.True(string.IsNullOrEmpty(id.Text));
            Assert.True(string.IsNullOrEmpty(json.Text));
            Assert.True(string.IsNullOrEmpty(view.FindControl<TextBox>("ChatSnapshot")!.Text));
            Assert.False(chat.IsConfirmingDelete);
            Assert.Null(await store.GetConversationJsonAsync(first.Id));
            Assert.Equal(other.ToStorageJson(), await store.GetConversationJsonAsync(other.Id));
            Assert.Equal(0, provider.Calls);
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

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ShellConversationFileExportUsesExplicitPickerAndPreservesExistingDestination()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("first").FullName);
            var workspace = WorkspaceId.Parse(shell.Presentation.CaptureOwner().Session!.Id);
            var store = shell.Presentation.CaptureOwner().Session!.Conversations;
            var first = (await new ConversationOperations().SaveAsync(workspace, store,
                [new(ConversationSpeaker.User, "one 🙂"), new(ConversationSpeaker.Assistant, "first")])).Conversation!;
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var picker = new ConversationFilePicker();
            view.SavePickerFactory = _ => picker;
            Press(window, window.FindControl<Button>("ChatToggle")!);
            view.FindControl<TextBox>("ChatConversationId")!.Text = first.Id;
            var export = view.FindControl<Button>("ChatExportFile")!;
            Assert.False(export.IsEffectivelyVisible);
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.CanExportFile && export.IsEffectivelyEnabled);
            Assert.Equal(0, picker.Calls);
            Assert.Equal("JSON-Datei speichern …", export.Content);
            await UntilAsync(() => chat.CanExportFile && export.IsEffectivelyEnabled);
            Press(window, export);
            await UntilAsync(() => chat.StorageStatus == "Dateiexport abgebrochen.");
            Assert.Equal(1, picker.Calls);
            Assert.True(chat.HasTranscript);
            var target = Path.Combine(root.FullName, "selected.json");
            picker.Path = target;
            await UntilAsync(() => chat.CanExportFile && export.IsEffectivelyEnabled);
            Press(window, export);
            await UntilAsync(() => chat.StorageStatus == "JSON-Datei gespeichert.");
            Assert.Equal(first.ToStorageJson(), await File.ReadAllTextAsync(target));
            await File.WriteAllTextAsync(target, "nicht ersetzen");
            chat.Language = Localization.UiLanguage.English;
            Assert.Equal("Save JSON file…", export.Content);
            await UntilAsync(() => chat.CanExportFile && export.IsEffectivelyEnabled);
            Press(window, export);
            await UntilAsync(() => chat.StorageStatus == "Destination file already exists and was not overwritten.");
            Assert.Equal("nicht ersetzen", await File.ReadAllTextAsync(target));
            Assert.Equal(first.ToStorageJson(), await store.GetConversationJsonAsync(first.Id));
            Assert.Equal(3, picker.Calls);
            var lateDestination = Path.Combine(root.FullName, "late.json");
            var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            picker.Pending = pending;
            await UntilAsync(() => chat.CanExportFile && export.IsEffectivelyEnabled);
            Press(window, export);
            await UntilAsync(() => picker.Calls == 4 && chat.IsStorageOperationPending);
            Assert.False(window.FindControl<Button>("ChatToggle")!.IsEffectivelyEnabled);
            // Deliberate host invalidation independent of the normal UI close veto.
            chat.ClosePanel();
            pending.TrySetResult(lateDestination);
            await UntilAsync(() => !chat.IsStorageOperationPending);
            Assert.False(File.Exists(lateDestination));
            Assert.Equal(first.ToStorageJson(), await store.GetConversationJsonAsync(first.Id));
            Assert.Equal(0, provider.Calls);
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

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ShellConversationListRequiresExplicitLoadAndOpenAndClearsAcrossWorkspaces()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("first").FullName);
            var workspace = WorkspaceId.Parse(shell.Presentation.CaptureOwner().Session!.Id);
            var store = shell.Presentation.CaptureOwner().Session!.Conversations;
            var first = (await new ConversationOperations().SaveAsync(workspace, store,
                [new(ConversationSpeaker.User, "private synthetic one"), new(ConversationSpeaker.Assistant, "first")])).Conversation!;
            var second = (await new ConversationOperations().SaveAsync(workspace, store,
                [new(ConversationSpeaker.User, "private synthetic two"), new(ConversationSpeaker.Assistant, "second")])).Conversation!;
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            Press(window, window.FindControl<Button>("ChatToggle")!);
            var list = view.FindControl<ListBox>("ChatHistory")!;
            var load = view.FindControl<Button>("ChatListHistory")!;
            var next = view.FindControl<Button>("ChatListNext")!;
            Assert.Empty(chat.ConversationHistory);
            Assert.Null(list.SelectedItem);
            Assert.Equal("Gespeicherte Gespräche anzeigen", load.Content);
            Press(window, load);
            await UntilAsync(() => chat.ConversationHistory.Count == 2);
            Assert.Equal(new[] { first.Id, second.Id }.Order(StringComparer.Ordinal),
                chat.ConversationHistory.Select(x => x.Id));
            Assert.False(next.IsEffectivelyEnabled);
            Assert.False(chat.HasTranscript);
            list.SelectedItem = chat.ConversationHistory.Single(x => x.Id == first.Id);
            await UntilAsync(() => chat.ConversationId == first.Id);
            Assert.False(chat.HasTranscript);
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.HasTranscript);
            Assert.Contains("private synthetic one", chat.Transcript, StringComparison.Ordinal);
            Assert.DoesNotContain("private synthetic two", chat.Transcript, StringComparison.Ordinal);
            chat.Language = Localization.UiLanguage.English;
            Assert.Equal("Show saved conversations", load.Content);
            Press(window, view.FindControl<Button>("ChatDelete")!);
            Press(window, view.FindControl<Button>("ChatConfirmDelete")!);
            await UntilAsync(() => !chat.IsStorageOperationPending);
            Assert.Empty(chat.ConversationHistory);
            Assert.Null(await store.GetConversationJsonAsync(first.Id));
            Assert.NotNull(await store.GetConversationJsonAsync(second.Id));
            Press(window, load);
            await UntilAsync(() => chat.ConversationHistory.Count == 1);
            Assert.Equal(second.Id, chat.ConversationHistory[0].Id);
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("second").FullName);
            Assert.Empty(chat.ConversationHistory);
            Assert.False(chat.HasTranscript);
            Assert.Equal(0, provider.Calls);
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

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task LateConversationListCannotPopulateAnotherWorkspace()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        var first = WorkspaceId.Create();
        var second = WorkspaceId.Create();
        var held = new HeldConversationList(first.Value);
        try
        {
            window.Show();
            chat.BindConversationWorkspace(first, held);
            Press(window, window.FindControl<Button>("ChatToggle")!);
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            Press(window, view.FindControl<Button>("ChatListHistory")!);
            await UntilAsync(() => held.Calls == 1 && chat.IsStorageOperationPending);
            Assert.False(window.FindControl<Button>("ChatToggle")!.IsEffectivelyEnabled);
            // The product's normal close/workspace controls are vetoed while storage is pending.
            // Simulate a host capability retirement directly, then deliver an uncooperative late read.
            chat.BindConversationWorkspace(second, new HeldConversationList(second.Value));
            held.Result.TrySetResult(new(ConversationListStatus.Completed,
                [new(Guid.NewGuid().ToString("N"), DateTimeOffset.UnixEpoch, 2)], null));
            await UntilAsync(() => !chat.IsStorageOperationPending);
            Assert.Empty(chat.ConversationHistory);
            Assert.False(chat.HasTranscript);
            Assert.Equal(0, provider.Calls);
        }
        finally
        {
            held.Result.TrySetResult(new(ConversationListStatus.Completed, [], null));
            provider.Release.TrySetResult();
            if (window.IsVisible) window.Close();
        }
    }

    private sealed class HeldConversationList(string id) : IWorkspaceConversationStore, IWorkspaceConversationListStore
    {
        public string WorkspaceId => id;
        internal int Calls { get; private set; }
        internal TaskCompletionSource<ConversationListPage> Result { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ConversationListPage> ListConversationsAsync(string? afterId, CancellationToken cancellationToken)
        {
            Calls++;
            return Result.Task;
        }
        public Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task WindowSessionRetirementCancelsConversationFilePublicationAfterStaging()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        using var release = new ManualResetEventSlim();
        var staged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.CreateSubdirectory("first").FullName);
            var session = Assert.IsType<MaiksB.Studio.Persistence.WorkspaceStore>(
                shell.Presentation.CaptureOwner().Session);
            var workspace = WorkspaceId.Parse(session.Id);
            var first = (await new ConversationOperations().SaveAsync(workspace, session.Conversations,
                [new(ConversationSpeaker.User, "one"), new(ConversationSpeaker.Assistant, "first")])).Conversation!;
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var destination = Path.Combine(root.FullName, "retired.json");
            var picker = new ConversationFilePicker { Path = destination };
            view.SavePickerFactory = _ => picker;
            session.ConversationExportStagedCheckpointOverride = () =>
            {
                staged.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test staging gate");
            };
            Press(window, window.FindControl<Button>("ChatToggle")!);
            view.FindControl<TextBox>("ChatConversationId")!.Text = first.Id;
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.CanExportFile);
            Press(window, view.FindControl<Button>("ChatExportFile")!);
            await staged.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // Independent window-session retirement, without cancelling the chat owner directly.
            shell.Operations.Deactivate();
            release.Set();
            await UntilAsync(() => !chat.IsStorageOperationPending);
            Assert.False(File.Exists(destination));
            Assert.Empty(Directory.GetFiles(root.FullName, ".maiksb-conversation-export-*.tmp"));
            Assert.Equal(first.ToStorageJson(), await session.Conversations.GetConversationJsonAsync(first.Id));
        }
        finally
        {
            release.Set();
            provider.Release.TrySetResult();
            if (window.IsVisible) window.Close();
            var resources = shell.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
            root.Delete(true);
        }
    }

    private sealed class ConversationFilePicker : IConversationJsonSaveFilePicker
    {
        internal string? Path { get; set; }
        internal int Calls { get; private set; }
        internal TaskCompletionSource<string?>? Pending { get; set; }
        public FolderPickerOperation PickFileAsync(string title, CancellationToken cancellationToken)
        {
            Calls++;
            return new(Pending?.Task ?? Task.FromResult(Path));
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task WorkspaceShellSavesAndReopensOnlyItsOwnConversation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            window.Show();
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var toggle = window.FindControl<Button>("ChatToggle")!;
            var id = view.FindControl<TextBox>("ChatConversationId")!;
            var first = root.CreateSubdirectory("first").FullName;
            var second = root.CreateSubdirectory("second").FullName;
            Assert.False(chat.HasConversationWorkspace);
            await shell.Workspace.OpenWorkspaceAsync(first);
            Press(window, toggle);
            Assert.True(chat.HasConversationWorkspace);
            view.FindControl<ComboBox>("ChatProviderSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ChatModelId")!.Text = "synthetic-model";
            view.FindControl<TextBox>("ChatPromptInput")!.Text = "synthetic prompt";
            Press(window, view.FindControl<Button>("ChatSendButton")!);
            await UntilAsync(() => chat.Response == "first");
            provider.Release.TrySetResult();
            await UntilAsync(() => chat.CanSaveConversation);
            Press(window, view.FindControl<Button>("ChatSave")!);
            await UntilAsync(() => chat.CanOpenConversation);
            var key = id.Text!;
            Assert.True(Guid.TryParseExact(key, "N", out _));
            await shell.Workspace.OpenWorkspaceAsync(second);
            Assert.False(chat.IsEnabled);
            Assert.True(string.IsNullOrEmpty(id.Text));
            Press(window, toggle);
            id.Text = key;
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.StorageStatus.Contains("nicht gefunden", StringComparison.OrdinalIgnoreCase));
            Assert.False(chat.HasTranscript);
            await shell.Workspace.OpenWorkspaceAsync(first);
            Press(window, toggle);
            id.Text = key;
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.HasTranscript);
            Assert.Contains("synthetic prompt", chat.Transcript);
            Assert.Contains("first late", chat.Transcript);
            Assert.Equal(1, provider.Calls);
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

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task SavedConversationSurvivesExplicitBackupAndIsolatedRestoreInShell()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        try
        {
            var originalRoot = root.CreateSubdirectory("original").FullName;
            var unrelatedRoot = root.CreateSubdirectory("unrelated").FullName;
            var snapshotPath = Path.Combine(root.FullName, "selected.sqlite");
            var restoredRoot = Path.Combine(root.FullName, "restored");
            var workspaceView = window.FindControl<WorkspaceView>("WorkspaceSelectionView")!;
            workspaceView.SnapshotPickerFactory = _ => new ConversationBackupPicker(snapshotPath);
            workspaceView.RestorePickerFactory = _ => new ConversationRestorePicker(snapshotPath, root.FullName);
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(originalRoot);
            var originalSession = shell.Presentation.CaptureOwner().Session!;
            var originalId = WorkspaceId.Parse(originalSession.Id);
            var view = window.FindControl<LocalChatPanelView>("ChatView")!;
            var toggle = window.FindControl<Button>("ChatToggle")!;
            var id = view.FindControl<TextBox>("ChatConversationId")!;
            Press(window, toggle);
            view.FindControl<ComboBox>("ChatProviderSelector")!.SelectedIndex = 0;
            view.FindControl<TextBox>("ChatModelId")!.Text = "synthetic-model";
            view.FindControl<TextBox>("ChatPromptInput")!.Text = "synthetic backup prompt";
            Press(window, view.FindControl<Button>("ChatSendButton")!);
            await UntilAsync(() => chat.Response == "first");
            provider.Release.TrySetResult();
            await UntilAsync(() => chat.CanSaveConversation);
            Press(window, view.FindControl<Button>("ChatSave")!);
            await UntilAsync(() => chat.CanOpenConversation);
            var key = id.Text!;
            var original = Assert.IsType<WorkspaceConversation>(
                (await new ConversationOperations().GetAsync(originalId, originalSession.Conversations, key)).Conversation);
            Assert.Equal(1, provider.Calls);

            Press(window, toggle);
            var backupToggle = workspaceView.FindControl<Button>("WorkspaceBackupRestoreToggle")!;
            var flyout = Assert.IsType<Flyout>(backupToggle.Flyout);
            flyout.ShowAt(backupToggle);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            var save = workspaceView.FindControl<Button>("SaveWorkspaceSnapshotButton")!;
            Assert.True(save.IsVisible);
            Assert.True(save.Command!.CanExecute(System.Reactive.Unit.Default));
            await shell.Workspace.SaveWorkspaceSnapshotCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal("Backup wurde gespeichert.", workspaceView.FindControl<TextBlock>("WorkspaceSnapshotStatus")!.Text);
            var bytes = await File.ReadAllBytesAsync(snapshotPath);
            flyout.Hide();

            // Delete only the original saved conversation after backup through the visible confirmation.
            Press(window, toggle);
            id.Text = key;
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.HasTranscript);
            Press(window, view.FindControl<Button>("ChatDelete")!);
            Press(window, view.FindControl<Button>("ChatConfirmDelete")!);
            await UntilAsync(() => !chat.IsStorageOperationPending);
            Assert.Null(await originalSession.Conversations.GetConversationJsonAsync(key));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(snapshotPath));
            Press(window, toggle);

            flyout.ShowAt(backupToggle);
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
            workspaceView.FindControl<TextBox>("RestoreWorkspaceFolderNameInput")!.Text = "restored";
            var restore = workspaceView.FindControl<Button>("RestoreWorkspaceSnapshotButton")!;
            Assert.True(restore.IsVisible);
            Assert.True(restore.Command!.CanExecute(System.Reactive.Unit.Default));
            await shell.Workspace.RestoreWorkspaceSnapshotCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal("Backup wiederhergestellt. Öffne den neuen Workspace anschließend ausdrücklich.",
                workspaceView.FindControl<TextBlock>("WorkspaceRestoreStatus")!.Text);
            Assert.Same(originalSession, shell.Presentation.CaptureOwner().Session);
            Assert.False(chat.HasTranscript);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(snapshotPath));
            flyout.Hide();

            await shell.Workspace.OpenWorkspaceAsync(unrelatedRoot);
            Press(window, toggle);
            id.Text = key;
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.StorageStatus.Contains("nicht gefunden", StringComparison.OrdinalIgnoreCase));
            Assert.False(chat.HasTranscript);
            await shell.Workspace.OpenWorkspaceAsync(restoredRoot);
            var restoredSession = shell.Presentation.CaptureOwner().Session!;
            Assert.NotEqual(originalId.Value, restoredSession.Id);
            Assert.Null(await originalSession.Conversations.GetConversationJsonAsync(key));
            Press(window, toggle);
            Assert.Empty(id.Text!);
            id.Text = key;
            Press(window, view.FindControl<Button>("ChatOpen")!);
            await UntilAsync(() => chat.HasTranscript);
            Assert.Contains("synthetic backup prompt", chat.Transcript);
            Assert.Contains("first late", chat.Transcript);
            Press(window, view.FindControl<Button>("ChatExport")!);
            await UntilAsync(() => chat.HasExport);
            Assert.True(WorkspaceConversation.TryParseStorageJson(chat.ExportJson, out var restored));
            Assert.Equal(key, restored!.Id);
            Assert.Equal(restoredSession.Id, restored.WorkspaceId);
            Assert.Equal(original.Messages, restored.Messages);
            Assert.Equal(original.CreatedAtUtc, restored.CreatedAtUtc);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(snapshotPath));
            Assert.Equal(1, provider.Calls);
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

    private sealed class ConversationBackupPicker(string path) : IWorkspaceSnapshotSaveFilePicker
    {
        public WorkspaceSnapshotPickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult<string?>(path));
    }

    private sealed class ConversationRestorePicker(string path, string parent) : IWorkspaceSnapshotRestorePicker
    {
        public FolderPickerOperation PickSnapshotFileAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult<string?>(path));
        public FolderPickerOperation PickTargetParentFolderAsync(string title, CancellationToken cancellationToken) =>
            new(Task.FromResult<string?>(parent));
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task PendingStoragePreventsShellNavigationUntilResultIsPresented()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider(new ControlledProvider(false));
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        HeldRead? held = null;
        Task? pending = null;
        try
        {
            window.Show();
            var first = root.CreateSubdirectory("first").FullName;
            var second = root.CreateSubdirectory("second").FullName;
            await shell.Workspace.OpenWorkspaceAsync(first);
            var id = WorkspaceId.Parse(shell.Presentation.CaptureOwner().Session!.Id);
            held = new HeldRead(id.Value);
            chat.BindConversationWorkspace(id, held);
            var toggle = window.FindControl<Button>("ChatToggle")!;
            var researchToggle = window.FindControl<Button>("ResearchToggle")!;
            Press(window, toggle);
            chat.ConversationId = Guid.NewGuid().ToString("N");
            pending = chat.OpenConversationCommand.Execute().ToTask();
            await held.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            Assert.False(toggle.IsEffectivelyEnabled);
            Assert.True(researchToggle.IsEffectivelyVisible);
            Assert.False(researchToggle.IsEffectivelyEnabled);
            Assert.False(window.FindControl<Button>("NotesToggle")!.IsEffectivelyEnabled);
            Assert.False(window.FindControl<Button>("LocalProviderToggle")!.IsEffectivelyEnabled);
            shell.ToggleResearchCommand.Execute().Subscribe();
            Assert.Null(shell.Research);
            shell.IsNotesPanelOpen = true;
            shell.IsLocalProviderPanelOpen = true;
            Assert.False(shell.IsNotesPanelOpen);
            Assert.False(shell.IsLocalProviderPanelOpen);
            await shell.Workspace.OpenWorkspaceAsync(second);
            Assert.Equal(first, shell.Workspace.WorkspacePath);
            window.Close();
            Assert.True(window.IsVisible);
            Assert.True(chat.IsEnabled);
            held.Result.TrySetResult(null);
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(chat.IsStorageOperationPending);
            Press(window, toggle);
            Assert.False(chat.IsEnabled);
            await UntilAsync(() => researchToggle.IsEffectivelyEnabled);
            Press(window, researchToggle);
            await UntilAsync(() => shell.Research is { IsBusy: false });
            Assert.False(chat.IsEnabled);
            await shell.ToggleChatCommand.Execute().ToTask();
            Assert.Null(shell.Research);
            Assert.True(chat.IsEnabled);
        }
        finally
        {
            held?.Result.TrySetResult(null);
            if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(5));
            if (window.IsVisible) window.Close();
            var resources = shell.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
            root.Delete(true);
        }
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlledShutdownVetoesPendingChatSaveUntilItSettles(bool failSave)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        HeldConversationStore? store = null;
        Task? save = null;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.FullName);
            var workspace = WorkspaceId.Parse(shell.Presentation.CaptureOwner().Session!.Id);
            var held = new HeldConversationStore(workspace.Value) { FailSave = failSave };
            store = held;
            chat.BindConversationWorkspace(workspace, held);
            shell.ToggleChatCommand.Execute().Subscribe();
            await PrepareCompletedChat(chat, provider);
            var coordinator = new DesktopShutdownCoordinator(shell.Operations,
                () => shell.Presentation.CaptureOwner().Resources, services.GetRequiredService<IUiDispatcher>(),
                TimeSpan.FromSeconds(2));

            save = chat.SaveConversationCommand.Execute().ToTask();
            await held.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(held.SavedConversation);
            Assert.True(chat.IsStorageOperationPending);

            Assert.Equal(DesktopShutdownResult.WaitingForCleanup,
                await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(shell.Operations.IsActive);
            Assert.True(window.IsVisible);
            window.Close();
            Assert.True(window.IsVisible);

            held.Release.TrySetResult();
            await save.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(chat.IsStorageOperationPending);
            Assert.Equal(!failSave, held.SavedConversation is not null);
            Assert.Equal(!failSave, chat.CanOpenConversation);

            Assert.Equal(DesktopShutdownResult.ReadyToExit,
                await coordinator.RequestShutdownAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(shell.Operations.IsActive);
            window.ApproveClose();
            window.Close();
            Assert.False(window.IsVisible);
        }
        finally
        {
            store?.Release.TrySetResult();
            if (save is not null) await save.WaitAsync(TimeSpan.FromSeconds(5));
            if (window.IsVisible) window.Close();
            var resources = shell.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ControlledShutdownVetoesPendingChatReadUntilUserReselects()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        using var services = DesktopServices.CreateProvider(new ControlledProvider(false));
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        HeldConversationStore? store = null;
        Task? read = null;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.FullName);
            var workspace = WorkspaceId.Parse(shell.Presentation.CaptureOwner().Session!.Id);
            Assert.True(WorkspaceConversation.TryCreate(workspace,
                [new(ConversationSpeaker.User, "question"), new(ConversationSpeaker.Assistant, "answer")], out var snapshot));
            store = new HeldConversationStore(workspace.Value) { ReadJson = snapshot!.ToStorageJson() };
            chat.BindConversationWorkspace(workspace, store);
            shell.ToggleChatCommand.Execute().Subscribe();
            chat.ConversationId = snapshot.Id;
            read = chat.OpenConversationCommand.Execute().ToTask();
            await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var shutdown = new DesktopShutdownCoordinator(shell.Operations,
                () => shell.Presentation.CaptureOwner().Resources, services.GetRequiredService<IUiDispatcher>(),
                TimeSpan.FromSeconds(2));

            Assert.Equal(DesktopShutdownResult.WaitingForCleanup, await shutdown.RequestShutdownAsync());
            Assert.True(shell.Operations.IsActive);
            chat.ConversationId = Guid.NewGuid().ToString("N");
            await read.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(store.ReadCancelled);
            Assert.False(chat.IsStorageOperationPending);
            Assert.Empty(chat.Transcript);
            Assert.Equal(DesktopShutdownResult.ReadyToExit, await shutdown.RequestShutdownAsync());
            window.ApproveClose();
            window.Close();
            Assert.False(window.IsVisible);
        }
        finally
        {
            store?.Release.TrySetResult();
            if (read is not null) await read.WaitAsync(TimeSpan.FromSeconds(5));
            if (window.IsVisible) window.Close();
            var resources = shell.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task AcceptedShutdownRejectsNewChatSaveAndReadAdmission()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var provider = new ControlledProvider(false);
        using var services = DesktopServices.CreateProvider(provider);
        var window = services.GetRequiredService<MainWindow>();
        var root = Directory.CreateTempSubdirectory();
        var shell = window.ViewModel!;
        var chat = shell.Chat!;
        HeldConversationStore? store = null;
        Task? save = null;
        Task? read = null;
        try
        {
            window.Show();
            await shell.Workspace.OpenWorkspaceAsync(root.FullName);
            var workspace = WorkspaceId.Parse(shell.Presentation.CaptureOwner().Session!.Id);
            store = new HeldConversationStore(workspace.Value);
            chat.BindConversationWorkspace(workspace, store);
            shell.ToggleChatCommand.Execute().Subscribe();
            await PrepareCompletedChat(chat, provider);
            var shutdown = new DesktopShutdownCoordinator(shell.Operations,
                () => shell.Presentation.CaptureOwner().Resources, services.GetRequiredService<IUiDispatcher>(),
                TimeSpan.FromSeconds(2));

            Assert.Equal(DesktopShutdownResult.ReadyToExit, await shutdown.RequestShutdownAsync());
            save = chat.SaveConversationCommand.Execute().ToTask();
            await UntilAsync(() => save.IsCompleted || store.SaveCalls != 0);
            Assert.Equal(0, store.SaveCalls);
            Assert.False(chat.IsStorageOperationPending);
            await save.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(WorkspaceConversation.TryCreate(workspace,
                [new(ConversationSpeaker.User, "question"), new(ConversationSpeaker.Assistant, "answer")], out var snapshot));
            chat.ConversationId = snapshot!.Id;
            store.ReadJson = snapshot.ToStorageJson();
            read = chat.OpenConversationCommand.Execute().ToTask();
            await UntilAsync(() => read.IsCompleted || store.ReadCalls != 0);
            Assert.Equal(0, store.ReadCalls);
            Assert.False(chat.IsStorageOperationPending);
            await read.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            store?.Release.TrySetResult();
            if (save is not null) await save.WaitAsync(TimeSpan.FromSeconds(5));
            if (read is not null) await read.WaitAsync(TimeSpan.FromSeconds(5));
            if (window.IsVisible) window.Close();
            var resources = shell.Presentation.CaptureOwner().Resources;
            if (resources is not null) await resources.DisposeAsync();
            root.Delete(true);
        }
    }

    private static async Task PrepareCompletedChat(LocalChatPanelViewModel chat, ControlledProvider provider)
    {
        chat.SelectedProviderId = "ollama";
        chat.ModelId = "synthetic-model";
        chat.Prompt = "synthetic prompt";
        provider.Release.TrySetResult();
        await chat.SendCommand.Execute().ToTask();
        await UntilAsync(() => chat.CanSaveConversation);
    }

    private sealed class HeldRead(string workspaceId) : IWorkspaceConversationStore
    {
        public string WorkspaceId => workspaceId;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            return Result.Task;
        }
        public Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class HeldConversationStore(string workspaceId) : IWorkspaceConversationStore
    {
        public string WorkspaceId => workspaceId;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SaveCalls { get; private set; }
        public int ReadCalls { get; private set; }
        public bool FailSave { get; init; }
        public bool ReadCancelled { get; private set; }
        public string? ReadJson { get; set; }
        public WorkspaceConversation? SavedConversation { get; private set; }

        public async Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken)
        {
            SaveCalls++;
            Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            if (FailSave) throw new IOException("synthetic storage failure");
            SavedConversation = conversation;
            return true;
        }

        public async Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken)
        {
            ReadCalls++;
            Started.TrySetResult();
            try { await Release.Task.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { ReadCancelled = true; throw; }
            return ReadJson;
        }

        public Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
            CancellationToken cancellationToken) => throw new NotSupportedException();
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
