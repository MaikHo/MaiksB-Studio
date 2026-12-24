using System.Reactive.Threading.Tasks;
using MaiksB.Studio.Core.Conversations;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;

namespace MaiksB.Studio.Tests;

public sealed partial class LocalChatPanelHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ManualSaveAndOpenUseWorkspaceSqliteWithoutResending()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        var workspace = WorkspaceId.Create();
        var provider = new FakeProvider();
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new AvaloniaUiDispatcher());
        var view = new LocalChatPanelView { DataContext = vm };
        var window = new Window { Content = view, Width = 640, Height = 850 };
        async Task Click(string name, Func<bool> done)
        {
            Dispatcher.UIThread.RunJobs();
            var button = view.FindControl<Button>(name)!;
            Assert.True(button.IsEffectivelyEnabled && button.Focus(), name);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!done()) await Task.Delay(10, deadline.Token);
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            var session = await WorkspaceStore.OpenAsync(root.FullName, workspace);
            vm.BindConversationWorkspace(workspace, session.Conversations);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            view.FindControl<ComboBox>("ChatProviderSelector")!.SelectedItem = vm.Providers.Single();
            await Click("ChatLoadModelsButton", () => vm.Models.Count == 1 && !vm.IsBusy);
            view.FindControl<ComboBox>("ChatModelSelector")!.SelectedItem = vm.Models.Single();
            view.FindControl<TextBox>("ChatPromptInput")!.Text = "Synthetic question";
            var save = view.FindControl<Button>("ChatSave")!;
            Assert.False(save.IsEffectivelyEnabled);
            await Click("ChatSendButton", () => vm.CanSaveConversation);
            var id = view.FindControl<TextBox>("ChatConversationId")!;
            Assert.True(string.IsNullOrEmpty(id.Text));
            await Click("ChatSave", () => vm.CanOpenConversation);
            Assert.StartsWith("Lokal gespeichert", view.FindControl<TextBlock>("ChatStorageStatus")!.Text);
            var key = id.Text!;
            Assert.True(Guid.TryParseExact(key, "N", out _));
            var reopened = await WorkspaceStore.OpenAsync(root.FullName, workspace);
            vm.BindConversationWorkspace(workspace, reopened.Conversations);
            vm.Language = UiLanguage.English;
            Assert.True(string.IsNullOrEmpty(id.Text));
            id.Text = key;
            await Click("ChatOpen", () => vm.HasTranscript);
            var transcript = view.FindControl<TextBox>("ChatSnapshot")!;
            Assert.Contains("You\nSynthetic question", transcript.Text);
            Assert.Contains("plain <a>text</a>", transcript.Text);
            Assert.Empty(vm.Prompt);
            Assert.Equal(1, provider.StreamCalls);
            vm.BindConversationWorkspace(WorkspaceId.Create(), reopened.Conversations);
            Assert.False(vm.CanOpenConversation);
            Assert.True(string.IsNullOrEmpty(transcript.Text));
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task LateReadsCannotSurviveReselectionRebindingOrDeactivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var catalog = new TextModelProviderCatalog([new FakeProvider()]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new AvaloniaUiDispatcher());
        var workspace = WorkspaceId.Create();
        Assert.True(WorkspaceConversation.TryCreate(workspace,
            [new(ConversationSpeaker.User, "question"), new(ConversationSpeaker.Assistant, "answer")], out var snapshot));
        foreach (Action change in new Action[]
        {
            () => { vm.ConversationId = string.Empty; vm.ConversationId = snapshot!.Id; },
            () => vm.BindConversationWorkspace(workspace, new HeldRead(workspace.Value)),
            () => { vm.IsEnabled = false; vm.IsEnabled = true; },
            () => vm.BindConversationWorkspace(default, null)
        })
        {
            var read = new HeldRead(workspace.Value);
            vm.BindConversationWorkspace(workspace, read);
            vm.ConversationId = snapshot!.Id;
            var pending = vm.OpenConversationCommand.Execute().ToTask();
            try
            {
                await read.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                change();
            }
            finally { read.Result.TrySetResult(snapshot.ToStorageJson()); }
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(vm.Transcript);
            Assert.Empty(vm.StorageStatus);
        }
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
        public Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task WorkspaceSwitchDropsUndoEvenWhenSaveHasAlreadyCommitted()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        var provider = new FakeProvider();
        var catalog = new TextModelProviderCatalog([provider]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new AvaloniaUiDispatcher());
        // Supply TextBox templates even when the headless application was initialized by another test.
        var styles = Avalonia.Application.Current!.Styles;
        var theme = styles.OfType<Avalonia.Themes.Fluent.FluentTheme>().Any() ? null : new Avalonia.Themes.Fluent.FluentTheme();
        if (theme is not null) styles.Add(theme);
        var view = new LocalChatPanelView { DataContext = vm };
        var control = new TextBox();
        var window = new Window { Content = new StackPanel { Children = { control, view } }, Width = 640, Height = 850 };
        void Undo(TextBox field)
        {
            field.ApplyTemplate();
            Assert.NotNull(field.Template);
            Assert.True(field.Focus());
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            window.KeyPress(Key.Z, modifier, PhysicalKey.Z, "z");
            window.KeyRelease(Key.Z, modifier, PhysicalKey.Z, "z");
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            var a = WorkspaceId.Create();
            var b = WorkspaceId.Create();
            var first = await WorkspaceStore.OpenAsync(root.CreateSubdirectory("a").FullName, a);
            var second = await WorkspaceStore.OpenAsync(root.CreateSubdirectory("b").FullName, b);
            var held = new HeldCommit(first.Conversations);
            vm.BindConversationWorkspace(a, held);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            const string question = "Synthetic question";
            Assert.True(control.Focus());
            window.KeyTextInput(question);
            Assert.Equal(question, control.Text);
            control.Text = string.Empty;
            Assert.True(control.CanUndo);
            Undo(control);
            Assert.True(control.CanRedo);
            Assert.Equal(question, control.Text);

            vm.SelectedProvider = vm.Providers.Single();
            await vm.LoadModelsCommand.Execute().ToTask();
            vm.SelectedModel = vm.Models.Single();
            var prompt = view.FindControl<TextBox>("ChatPromptInput")!;
            var id = view.FindControl<TextBox>("ChatConversationId")!;
            Assert.True(prompt.Focus());
            window.KeyTextInput(question);
            Assert.Equal(question, vm.Prompt);
            await vm.SendCommand.Execute().ToTask();
            Assert.True(id.Focus());
            var priorId = Guid.NewGuid().ToString("N");
            window.KeyTextInput(priorId);
            Assert.Equal(priorId, vm.ConversationId);
            var save = vm.SaveConversationCommand.Execute().ToTask();
            try
            {
                await held.Committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                vm.BindConversationWorkspace(b, second.Conversations);
            }
            finally { held.Release.TrySetResult(); }
            await save.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(vm.Prompt);
            Assert.Empty(vm.ConversationId);
            Undo(prompt);
            Undo(id);
            Assert.Equal((string.Empty, string.Empty, string.Empty, string.Empty),
                (prompt.Text, vm.Prompt, id.Text, vm.ConversationId));
            Assert.Empty(vm.StorageStatus);
            Assert.Equal(1, provider.StreamCalls);
            var key = await held.Committed.Task;
            Assert.NotNull(await first.Conversations.GetConversationJsonAsync(key));
            Assert.Null(await second.Conversations.GetConversationJsonAsync(key));
        }
        finally
        {
            window.Close();
            if (theme is not null) styles.Remove(theme);
            root.Delete(true);
        }
    }

    private sealed class HeldCommit(IWorkspaceConversationStore store) : IWorkspaceConversationStore
    {
        public string WorkspaceId => store.WorkspaceId;
        public TaskCompletionSource<string> Committed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken)
        {
            var saved = await store.SaveConversationAsync(conversation, cancellationToken);
            if (saved) Committed.TrySetResult(conversation.Id);
            await Release.Task;
            return saved;
        }
        public Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task StorageDispatchFailureReleasesReadAndAllowsReactivation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        var catalog = new TextModelProviderCatalog([new FakeProvider()]);
        var dispatcher = new RecoverableDispatcher();
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, dispatcher, UiLanguage.English);
        using var errors = vm.OpenConversationCommand.ThrownExceptions.Subscribe(_ => { });
        try
        {
            var workspace = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root.FullName, workspace);
            var saved = await new ConversationOperations().SaveAsync(workspace, session.Conversations,
                [new(ConversationSpeaker.User, "question"), new(ConversationSpeaker.Assistant, "answer")]);
            vm.BindConversationWorkspace(workspace, session.Conversations);
            vm.ConversationId = saved.Conversation!.Id;
            dispatcher.FailNextInvoke();
            var failure = await Record.ExceptionAsync(() => vm.OpenConversationCommand.Execute().ToTask());
            Assert.Equal(1, dispatcher.FailedInvokeCount);
            vm.IsEnabled = false;
            vm.IsEnabled = true;
            Assert.Null(failure);
            Assert.Empty(vm.Transcript);
            Assert.True(vm.CanOpenConversation);
            await vm.OpenConversationCommand.Execute().ToTask();
            Assert.Contains("answer", vm.Transcript);
            dispatcher.FailNextInvoke();
            await vm.OpenConversationCommand.Execute().ToTask();
            Assert.True(vm.CanOpenConversation);
            Assert.Equal("Could not open conversation.", vm.StorageStatus);
            Assert.Empty(vm.Transcript);
        }
        finally { root.Delete(true); }
    }
}
