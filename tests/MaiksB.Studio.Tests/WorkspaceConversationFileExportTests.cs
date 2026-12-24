using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceConversationFileExportTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task PublishesExactValidatedJsonOnlyToExplicitNewFile()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var managed = Directory.CreateDirectory(Path.Combine(root, "managed")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(root, "out")).FullName;
            var store = await WorkspaceStore.OpenAsync(managed, id);
            var conversation = await Save(id, store, "Grüße 🙂");
            var workspaceBytes = await File.ReadAllBytesAsync(store.WorkspaceFilePath);
            var destination = Path.Combine(target, "selected.json");
            var result = await Export(id, store, conversation, destination);
            Assert.Equal(ConversationFileExportStatus.Exported, result);
            Assert.Equal(conversation.ToStorageJson(), await File.ReadAllTextAsync(destination));
            Assert.Equal(workspaceBytes, await File.ReadAllBytesAsync(store.WorkspaceFilePath));
            Assert.Equal(ConversationFileExportStatus.DestinationExists, await Export(id, store, conversation, destination));
            Assert.Equal(conversation.ToStorageJson(), await File.ReadAllTextAsync(destination));
            Assert.Empty(Directory.GetFiles(target, ".maiksb-conversation-export-*.tmp"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RefusesManagedSourceRelativeAndOtherWorkspaceDestinations()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var managed = Directory.CreateDirectory(Path.Combine(root, "managed")).FullName;
            var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            var store = await WorkspaceStore.OpenAsync(managed, id);
            var selected = await Save(id, store, "one");
            var grantId = Guid.NewGuid().ToString("N");
            await store.GrantSourceAsync(grantId, source);
            var destination = Path.Combine(root, "other.json");
            Assert.Equal(ConversationFileExportStatus.WorkspaceMismatch,
                await Export(WorkspaceId.Create(), store, selected, destination));
            Assert.Equal(ConversationFileExportStatus.DestinationNotAllowed,
                await Export(id, store, selected, Path.Combine(managed, "forbidden.json")));
            Assert.Equal(ConversationFileExportStatus.DestinationNotAllowed,
                await Export(id, store, selected, Path.Combine(source, "forbidden.json")));
            await store.DisableSourceAsync(grantId);
            Assert.Equal(ConversationFileExportStatus.DestinationNotAllowed,
                await Export(id, store, selected, Path.Combine(source, "forbidden.json")));
            Assert.Equal(ConversationFileExportStatus.Failed,
                await Export(id, store, selected, "relative.json"));
            Assert.Equal(ConversationFileExportStatus.Failed,
                await Export(id, store, selected, Path.Combine(root, "wrong.md")));
            Assert.Empty(Directory.GetFiles(root));
            Assert.Empty(Directory.GetFiles(source));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RejectsMissingChangedOrCancelledSnapshotWithoutPublishing()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var managed = Directory.CreateDirectory(Path.Combine(root, "managed")).FullName;
            var store = await WorkspaceStore.OpenAsync(managed, id);
            var selected = await Save(id, store, "selected");
            var missing = Assert.IsType<WorkspaceConversation>((await new ConversationOperations()
                .GetAsync(id, store.Conversations, selected.Id)).Conversation);
            Assert.Equal(ConversationOperationStatus.Completed,
                await new ConversationOperations().DeleteAsync(id, store.Conversations, missing));
            var destination = Path.Combine(root, "never.json");
            Assert.Equal(ConversationFileExportStatus.NotFound, await Export(id, store, selected, destination));

            selected = await Save(id, store, "selected again");
            Assert.True(WorkspaceConversation.TryCreateStored(selected.Id, selected.WorkspaceId,
                selected.CreatedAtUtc.UtcTicks,
                [new(ConversationSpeaker.User, "different"), new(ConversationSpeaker.Assistant, "different reply")],
                out var modified));
            Assert.Equal(ConversationFileExportStatus.Conflict, await Export(id, store, modified!, destination));
            using var cancel = new CancellationTokenSource();
            store.ConversationExportStagedCheckpointOverride = () => cancel.Cancel();
            Assert.Equal(ConversationFileExportStatus.Cancelled, await Export(id, store, selected, destination, cancel.Token));
            Assert.False(File.Exists(destination));
            Assert.Empty(Directory.GetFiles(root, ".maiksb-conversation-export-*.tmp"));
            Assert.Equal(selected.ToStorageJson(), (await new ConversationOperations()
                .ExportJsonAsync(id, store.Conversations, selected.Id)).JsonPayload);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ConcurrentExportsLeaveExactlyOneCompleteWinner()
    {
        var root = NewRoot();
        try
        {
            var id = WorkspaceId.Create();
            var managed = Directory.CreateDirectory(Path.Combine(root, "managed")).FullName;
            var store = await WorkspaceStore.OpenAsync(managed, id);
            var first = await Save(id, store, "first");
            var second = await Save(id, store, "second");
            var target = Path.Combine(root, "winner.json");
            using var barrier = new Barrier(2);
            store.ConversationExportStagedCheckpointOverride = () =>
            {
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
                    throw new TimeoutException("Both stages must be complete.");
            };
            var results = await Task.WhenAll(Export(id, store, first, target), Export(id, store, second, target));
            Assert.Single(results, s => s == ConversationFileExportStatus.Exported);
            Assert.Single(results, s => s == ConversationFileExportStatus.DestinationExists);
            Assert.Equal((results[0] == ConversationFileExportStatus.Exported ? first : second).ToStorageJson(),
                await File.ReadAllTextAsync(target));
            Assert.Empty(Directory.GetFiles(root, ".maiksb-conversation-export-*.tmp"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [Trait("Suite", "Unit")]
    [InlineData(@"\server\share\file.json", false, false)]
    [InlineData(@"\\server\share\file.json", false, true)]
    [InlineData(@"\/server/share/file.json", false, true)]
    [InlineData(@"/\server/share/file.json", false, true)]
    [InlineData(@"//server/share/file.json", false, true)]
    [InlineData(@"\\?\C:\file.json", false, true)]
    [InlineData(@"\\.\C:\file.json", false, true)]
    [InlineData(@"C:relative.json", false, false)]
    [InlineData(@"C:\file.txt:stream.json", false, false)]
    [InlineData(@"C:\folder\file.json", true, false)]
    [InlineData(@"D:/folder/file.json", true, false)]
    public void WindowsDestinationGuardIsLexicalAndDoesNotResolveOrContactHosts(string path, bool normal, bool unc)
    {
        Assert.Equal(normal, WorkspaceDatabaseFiles.IsNormalWindowsDrivePath(path));
        Assert.Equal(unc, WorkspaceDatabaseFiles.HasWindowsUncOrDevicePrefix(path));
    }

    private static string NewRoot() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "MaiksB-convfile-" + Guid.NewGuid().ToString("N"))).FullName;
    private static async Task<WorkspaceConversation> Save(WorkspaceId id, WorkspaceStore store, string text) =>
        Assert.IsType<WorkspaceConversation>((await new ConversationOperations().SaveAsync(id, store.Conversations,
            [new(ConversationSpeaker.User, text), new(ConversationSpeaker.Assistant, "Antwort")])).Conversation);
    private static Task<ConversationFileExportStatus> Export(WorkspaceId id, WorkspaceStore store,
        WorkspaceConversation snapshot, string path, CancellationToken token = default) =>
        new ExportWorkspaceConversationFile().ExecuteAsync(id, store.ConversationFileExport, snapshot, path, token);
}
