using System.Reactive.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Localization;
using MaiksB.Studio.Persistence;
using MaiksB.Studio.ViewModels;
using MaiksB.Studio.Views;

namespace MaiksB.Studio.Tests;

public sealed partial class LocalChatPanelHeadlessTests
{
    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task SameIdInTwoWorkspacesNeverTransfersAnExportOrConfirmation()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        var a = WorkspaceId.Create();
        var b = WorkspaceId.Create();
        var catalog = new TextModelProviderCatalog([new FakeProvider()]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new AvaloniaUiDispatcher());
        try
        {
            var first = (await WorkspaceStore.OpenAsync(root.CreateSubdirectory("a").FullName, a)).Conversations;
            var second = (await WorkspaceStore.OpenAsync(root.CreateSubdirectory("b").FullName, b)).Conversations;
            var original = (await new ConversationOperations().SaveAsync(a, first,
                [new(ConversationSpeaker.User, "one"), new(ConversationSpeaker.Assistant, "first")])).Conversation!;
            Assert.True(WorkspaceConversation.TryCreateStored(original.Id, b.Value, original.CreatedAtUtc.UtcTicks,
                [new(ConversationSpeaker.User, "two"), new(ConversationSpeaker.Assistant, "second")], out var other));
            Assert.True(await second.SaveConversationAsync(other!));
            vm.BindConversationWorkspace(a, first);
            vm.ConversationId = original.Id;
            await vm.OpenConversationCommand.Execute().ToTask();
            await vm.ExportConversationCommand.Execute().ToTask();
            Assert.Equal(original.ToStorageJson(), vm.ExportJson);
            await vm.RequestDeleteCommand.Execute().ToTask();
            Assert.True(vm.CanConfirmDelete);

            vm.BindConversationWorkspace(b, second);
            vm.ConversationId = original.Id;
            Assert.Empty(vm.ExportJson);
            Assert.Empty(vm.Transcript);
            Assert.False(vm.IsConfirmingDelete);
            await vm.ConfirmDeleteCommand.Execute().ToTask();
            await vm.OpenConversationCommand.Execute().ToTask();
            await vm.ExportConversationCommand.Execute().ToTask();
            Assert.Equal(other!.ToStorageJson(), vm.ExportJson);
            await vm.RequestDeleteCommand.Execute().ToTask();
            await vm.ConfirmDeleteCommand.Execute().ToTask();
            Assert.Null(await second.GetConversationJsonAsync(original.Id));
            Assert.Equal(original.ToStorageJson(), await first.GetConversationJsonAsync(original.Id));
            Assert.Empty(vm.ExportJson);
            Assert.Empty(vm.Transcript);
        }
        finally { root.Delete(true); }
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ChangedOrMissingSnapshotRequiresReopen(bool delete, bool replace)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var root = Directory.CreateTempSubdirectory();
        var workspace = WorkspaceId.Create();
        var catalog = new TextModelProviderCatalog([new FakeProvider()]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog,
            new AvaloniaUiDispatcher(), UiLanguage.English);
        try
        {
            var store = (await WorkspaceStore.OpenAsync(root.FullName, workspace)).Conversations;
            var operations = new ConversationOperations();
            var original = (await operations.SaveAsync(workspace, store,
                [new(ConversationSpeaker.User, "original"), new(ConversationSpeaker.Assistant, "answer")])).Conversation!;
            vm.BindConversationWorkspace(workspace, store);
            vm.ConversationId = original.Id;
            await vm.OpenConversationCommand.Execute().ToTask();
            await vm.ExportConversationCommand.Execute().ToTask();
            Assert.Equal(original.ToStorageJson(), vm.ExportJson);
            if (delete) await vm.RequestDeleteCommand.Execute().ToTask();

            Assert.Equal(ConversationOperationStatus.Completed, await operations.DeleteAsync(workspace, store, original));
            string? expected = null;
            if (replace)
            {
                Assert.True(WorkspaceConversation.TryCreateStored(original.Id, workspace.Value, original.CreatedAtUtc.UtcTicks,
                    [new(ConversationSpeaker.User, "replacement"), new(ConversationSpeaker.Assistant, "new answer")], out var changed));
                Assert.True(await store.SaveConversationAsync(changed!));
                expected = changed!.ToStorageJson();
            }
            await (delete ? vm.ConfirmDeleteCommand : vm.ExportConversationCommand).Execute().ToTask();
            Assert.Equal(replace ? "Conversation changed. Open it again." : "Conversation not found.", vm.StorageStatus);
            Assert.Empty(vm.Transcript);
            Assert.Empty(vm.ExportJson);
            Assert.False(vm.CanConfirmDelete);
            Assert.Equal(expected, await store.GetConversationJsonAsync(original.Id));
        }
        finally { root.Delete(true); }
    }

    [AvaloniaTheory, Trait("Suite", "Headless")]
    [InlineData(true, "workspace")]
    [InlineData(false, "capability")]
    [InlineData(true, "id")]
    [InlineData(false, "deactivate")]
    [InlineData(true, "cancel")]
    [InlineData(false, "cancel")]
    [InlineData(true, "error")]
    [InlineData(false, "error")]
    public async Task SnapshotCommandsHoldAdmissionAndDiscardLateResults(bool delete, string change)
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var workspace = WorkspaceId.Create();
        var store = new DelayedSnapshot(workspace);
        var provider = new FakeProvider();
        var catalog = new TextModelProviderCatalog([provider]);
        var dispatcher = new AvaloniaUiDispatcher();
        var operations = new WorkspaceOperationLifecycle(dispatcher);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, dispatcher, UiLanguage.English)
            { WindowOperations = operations };
        vm.BindConversationWorkspace(workspace, store);
        vm.ConversationId = store.Snapshot.Id;
        await vm.OpenConversationCommand.Execute().ToTask();
        Assert.True(vm.CanUseSnapshot);
        if (delete) await vm.RequestDeleteCommand.Execute().ToTask();
        var action = delete ? vm.ConfirmDeleteCommand : vm.ExportConversationCommand;
        Assert.True(operations.TryBeginShutdown());
        await action.Execute().ToTask();
        Assert.False(store.Started.Task.IsCompleted);
        Assert.False(vm.IsStorageOperationPending);
        operations.ResumeAfterShutdownVeto();

        var pending = action.Execute().ToTask();
        try
        {
            await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.IsStorageOperationPending);
            Assert.False(vm.CanOpenConversation);
            Assert.False(vm.CanUseSnapshot);
            Assert.False(vm.CanConfirmDelete);
            Assert.False(operations.TryBeginShutdown());
            switch (change)
            {
                case "workspace":
                    var next = WorkspaceId.Create();
                    vm.BindConversationWorkspace(next, new DelayedSnapshot(next));
                    break;
                case "capability": vm.BindConversationWorkspace(workspace, new DelayedSnapshot(workspace)); break;
                case "id": vm.ConversationId = string.Empty; vm.ConversationId = store.Snapshot.Id; break;
                case "deactivate": vm.IsEnabled = false; vm.IsEnabled = true; break;
                case "cancel": await vm.CancelCommand.Execute().ToTask(); break;
                case "error": store.Fail = true; break;
            }
            Assert.Equal(change != "error", store.Token.IsCancellationRequested);
            Assert.True(vm.IsStorageOperationPending);
            Assert.False(operations.TryBeginShutdown());
        }
        finally
        {
            store.Release.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.True(operations.TryBeginShutdown());
        Assert.False(vm.IsStorageOperationPending);
        Assert.Empty(vm.Transcript);
        Assert.Empty(vm.ExportJson);
        Assert.False(vm.IsConfirmingDelete);
        if (change == "error")
            Assert.Equal(delete ? "Deletion could not be confirmed. Open the conversation again." :
                "Could not display JSON. Open the conversation again.", vm.StorageStatus);
        else Assert.Empty(vm.StorageStatus);
        Assert.Equal(0, provider.StreamCalls);
    }

    [AvaloniaFact, Trait("Suite", "Headless")]
    public async Task ConfirmationCannotFollowIdOrCapabilityChanges()
    {
        WorkspaceWindowSmokeTests.SetupHeadless();
        var workspace = WorkspaceId.Create();
        var store = new DelayedSnapshot(workspace);
        var catalog = new TextModelProviderCatalog([new FakeProvider()]);
        using var vm = new LocalChatPanelViewModel(new StreamTextModelRequest(catalog), catalog, new AvaloniaUiDispatcher());
        foreach (var rebind in new[] { false, true })
        {
            store.ReadyForOpen = true;
            vm.BindConversationWorkspace(workspace, store);
            vm.ConversationId = store.Snapshot.Id;
            await vm.OpenConversationCommand.Execute().ToTask();
            await vm.RequestDeleteCommand.Execute().ToTask();
            Assert.True(vm.CanConfirmDelete);
            if (rebind) vm.BindConversationWorkspace(workspace, new DelayedSnapshot(workspace));
            else vm.ConversationId = Guid.NewGuid().ToString("N");
            vm.ConversationId = store.Snapshot.Id;
            Assert.False(vm.IsConfirmingDelete);
            await vm.ConfirmDeleteCommand.Execute().ToTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(store.Started.Task.IsCompleted);
        }
    }

    private sealed class DelayedSnapshot : IWorkspaceConversationStore
    {
        public DelayedSnapshot(WorkspaceId workspace)
        {
            Assert.True(WorkspaceConversation.TryCreate(workspace,
                [new(ConversationSpeaker.User, "question"), new(ConversationSpeaker.Assistant, "answer")], out var value));
            Snapshot = value!;
        }

        public WorkspaceConversation Snapshot { get; }
        public string WorkspaceId => Snapshot.WorkspaceId;
        public bool ReadyForOpen { get; set; } = true;
        public bool Fail { get; set; }
        public CancellationToken Token { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private async Task DelayAsync(CancellationToken token)
        {
            Token = token;
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (Fail) throw new IOException("synthetic failure");
        }

        public async Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken)
        {
            if (!ReadyForOpen) await DelayAsync(cancellationToken);
            ReadyForOpen = false;
            return Snapshot.ToStorageJson();
        }

        public async Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
            CancellationToken cancellationToken)
        {
            await DelayAsync(cancellationToken);
            return ConversationDeleteStoreStatus.Deleted;
        }

        public Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
