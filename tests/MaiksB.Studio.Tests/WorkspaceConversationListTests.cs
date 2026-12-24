using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceConversationListTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task WorkspacePageIsBoundedStableAcrossReopenAndDoesNotMutateOrCrossWorkspace()
    {
        var root = Directory.CreateTempSubdirectory("MaiksB-convlist-");
        try
        {
            var a = WorkspaceId.Create();
            var b = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root.FullName, a);
            var other = await WorkspaceStore.OpenAsync(root.FullName, b);
            for (var i = 52; i >= 1; i--)
            {
                var snapshot = Create(a, i);
                Assert.True(await store.Conversations.SaveConversationAsync(snapshot));
            }
            Assert.True(await other.Conversations.SaveConversationAsync(Create(b, 99)));
            await store.SetAsync("not-conversation", "unrelated");
            var workspaceBytes = await File.ReadAllBytesAsync(store.WorkspaceFilePath);
            var service = new ListWorkspaceConversations();
            var first = await service.ExecuteAsync(a, store, null);
            Assert.Equal(ConversationListStatus.Completed, first.Status);
            Assert.Equal(50, first.Entries.Count);
            Assert.Equal(Id(50), first.NextCursor);
            Assert.Equal(Enumerable.Range(1, 50).Select(Id), first.Entries.Select(e => e.Id));
            Assert.All(first.Entries, x => Assert.Equal(2, x.MessageCount));
            Assert.Equal(Create(a, 1).CreatedAtUtc, first.Entries[0].CreatedAtUtc);
            var reopened = await WorkspaceStore.OpenAsync(root.FullName, a);
            var second = await service.ExecuteAsync(a, reopened, first.NextCursor);
            Assert.Equal(new[] { Id(51), Id(52) }, second.Entries.Select(e => e.Id));
            Assert.Null(second.NextCursor);
            var empty = await service.ExecuteAsync(a, reopened, Id(52));
            Assert.Equal(ConversationListStatus.Completed, empty.Status);
            Assert.Empty(empty.Entries);
            Assert.Equal(ConversationListStatus.WorkspaceMismatch, (await service.ExecuteAsync(b, store, null)).Status);
            Assert.Equal(new[] { Id(99) }, (await service.ExecuteAsync(b, other, null)).Entries.Select(e => e.Id));
            Assert.Equal(workspaceBytes, await File.ReadAllBytesAsync(store.WorkspaceFilePath));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DamagedOrForeignRowFailsTheWholePageWithoutReturningPayload()
    {
        var root = Directory.CreateTempSubdirectory("MaiksB-convlist-");
        try
        {
            var workspace = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root.FullName, workspace);
            Assert.True(await store.Conversations.SaveConversationAsync(Create(workspace, 1)));
            using var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath);
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
            command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + Id(2));
            command.Parameters.AddWithValue("$value", Create(WorkspaceId.Create(), 2).ToStorageJson());
            Assert.Equal(1, command.ExecuteNonQuery());
            var service = new ListWorkspaceConversations();
            var invalid = await service.ExecuteAsync(workspace, store, null);
            Assert.Equal(ConversationListStatus.Invalid, invalid.Status);
            Assert.Empty(invalid.Entries);
            Assert.Null(invalid.NextCursor);
            command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
            command.Parameters["$value"].Value = "{ broken";
            Assert.Equal(1, command.ExecuteNonQuery());
            Assert.Equal(ConversationListStatus.Invalid, (await service.ExecuteAsync(workspace, store, null)).Status);
            Assert.Equal(ConversationListStatus.Invalid, (await service.ExecuteAsync(workspace, store, "not-an-id")).Status);
            Assert.Equal("{ broken", await store.GetAsync("chat.conversation.v1:" + Id(2)));
        }
        finally { root.Delete(true); }
    }

    private static string Id(int n) => n.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);
    private static WorkspaceConversation Create(WorkspaceId workspace, int number)
    {
        Assert.True(WorkspaceConversation.TryCreateStored(Id(number), workspace.Value,
            DateTimeOffset.UnixEpoch.AddMinutes(number).UtcTicks,
            [new(ConversationSpeaker.User, "synthetic"), new(ConversationSpeaker.Assistant, "answer")], out var result));
        return result!;
    }
}
