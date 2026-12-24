using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceSnapshotConversationTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SnapshotIncludesSavedConversationAndRemainsUnchangedAfterLiveDeletion()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-snapshot-conversation-" + Guid.NewGuid().ToString("N"));
        var output = root + "-chosen-output";
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(output);
        try
        {
            var workspaceId = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspaceId);
            IWorkspaceSession workspaceSession = session;
            var operations = new ConversationOperations();
            ConversationMessage[] messages =
            [
                new(ConversationSpeaker.User, "synthetic backup conversation question"),
                new(ConversationSpeaker.Assistant, "synthetic backup conversation answer")
            ];

            var saved = await operations.SaveAsync(workspaceId, workspaceSession.Conversations, messages);
            Assert.Equal(ConversationOperationStatus.Completed, saved.Status);
            var conversation = Assert.IsType<WorkspaceConversation>(saved.Conversation);
            var snapshotPath = Path.Combine(output, "conversation-backup.sqlite");

            var snapshotResult = await new CreateWorkspaceSnapshot().ExecuteAsync(workspaceId,
                workspaceSession.SnapshotStore, snapshotPath);

            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshotResult.Status);
            Assert.True(File.Exists(snapshotPath));
            string storedJson;
            using (var snapshot = SqliteTestConnectionFactory.Open(snapshotPath, SqliteOpenMode.ReadOnly))
            using (var command = snapshot.CreateCommand())
            {
                command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + conversation.Id);
                storedJson = Assert.IsType<string>(command.ExecuteScalar());
            }

            Assert.True(WorkspaceConversation.TryParseStorageJson(storedJson, out var savedConversation));
            Assert.Equal(conversation.Id, savedConversation!.Id);
            Assert.Equal(workspaceId.Value, savedConversation.WorkspaceId);
            Assert.Equal(messages, savedConversation.Messages);
            var snapshotBytes = await File.ReadAllBytesAsync(snapshotPath);

            Assert.Equal(ConversationOperationStatus.Completed,
                await operations.DeleteAsync(workspaceId, workspaceSession.Conversations, conversation));
            Assert.Equal(ConversationOperationStatus.NotFound,
                (await operations.GetAsync(workspaceId, workspaceSession.Conversations, conversation.Id)).Status);

            Assert.Equal(snapshotBytes, await File.ReadAllBytesAsync(snapshotPath));
            using var reopenedSnapshot = SqliteTestConnectionFactory.Open(snapshotPath, SqliteOpenMode.ReadOnly);
            using var reopenedCommand = reopenedSnapshot.CreateCommand();
            reopenedCommand.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
            reopenedCommand.Parameters.AddWithValue("$key", "chat.conversation.v1:" + conversation.Id);
            var retainedJson = Assert.IsType<string>(reopenedCommand.ExecuteScalar());
            Assert.Equal(storedJson, retainedJson);
            Assert.True(WorkspaceConversation.TryParseStorageJson(retainedJson, out var retainedConversation));
            Assert.Equal(messages, retainedConversation!.Messages);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(output, recursive: true);
        }
    }
}
