using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

/// <summary>Verifies explicit completed transcript persistence in the authoritative workspace values store.</summary>
public sealed class WorkspaceConversationTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task MaximumEscapedAndUnicodeTranscriptSavesAndReopensThroughSqlite()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var workspaceId = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(root, workspaceId);
            var text = new string('<', WorkspaceConversation.MaximumMessageLength - 3) + "é🙂";
            Assert.Equal(WorkspaceConversation.MaximumMessageLength, text.Length);
            var messages = new[]
            {
                new ConversationMessage(ConversationSpeaker.User, text),
                new ConversationMessage(ConversationSpeaker.Assistant, text),
                new ConversationMessage(ConversationSpeaker.User, text),
                new ConversationMessage(ConversationSpeaker.Assistant, text)
            };
            Assert.Equal(WorkspaceConversation.MaximumTotalContentLength, messages.Sum(message => message.Content.Length));

            var operations = new ConversationOperations();
            var saved = await operations.SaveAsync(workspaceId, session.Conversations, messages);
            Assert.Equal(ConversationOperationStatus.Completed, saved.Status);
            var reopenedSession = await WorkspaceStore.OpenAsync(root, workspaceId);
            var reopened = await operations.GetAsync(workspaceId, reopenedSession.Conversations, saved.Conversation!.Id);
            Assert.Equal(ConversationOperationStatus.Completed, reopened.Status);
            Assert.Equal(messages, reopened.Conversation!.Messages);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExplicitSaveReopensInSameWorkspaceAndRemainsIsolatedAndNonReplacing()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var firstId = WorkspaceId.Create();
            var otherId = WorkspaceId.Create();
            var firstSession = await WorkspaceStore.OpenAsync(root, firstId);
            await firstSession.SetAsync("existing.synthetic.value", "preserve this");
            var messages = new[]
            {
                new ConversationMessage(ConversationSpeaker.User, "synthetic question"),
                new ConversationMessage(ConversationSpeaker.Assistant, "synthetic answer")
            };
            var operations = new ConversationOperations();
            var saved = await operations.SaveAsync(firstId, firstSession.Conversations, messages);
            Assert.Equal(ConversationOperationStatus.Completed, saved.Status);
            var conversation = Assert.IsType<WorkspaceConversation>(saved.Conversation);
            string originalJson;
            using (var connection = SqliteTestConnectionFactory.Open(firstSession.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + conversation.Id);
                originalJson = (string)command.ExecuteScalar()!;
            }

            // A repeated attempt with the same stable ID is insert-only and cannot replace the first row.
            var replacement = WorkspaceConversation.TryCreateStored(conversation.Id, firstId.Value,
                conversation.CreatedAtUtc.UtcTicks,
                [new ConversationMessage(ConversationSpeaker.User, "changed"),
                 new ConversationMessage(ConversationSpeaker.Assistant, "replacement")], out var replacementValue);
            Assert.True(replacement);
            Assert.False(await firstSession.Conversations.SaveConversationAsync(replacementValue!));
            using (var connection = SqliteTestConnectionFactory.Open(firstSession.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT value FROM workspace_values WHERE key=$key;";
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + conversation.Id);
                Assert.Equal(originalJson, command.ExecuteScalar());
            }

            var reopened = await WorkspaceStore.OpenAsync(root, firstId);
            var read = await operations.GetAsync(firstId, reopened.Conversations, conversation.Id);
            Assert.Equal(ConversationOperationStatus.Completed, read.Status);
            Assert.Equal(messages, read.Conversation!.Messages);
            Assert.Equal("preserve this", await reopened.GetAsync("existing.synthetic.value"));

            var other = await WorkspaceStore.OpenAsync(root, otherId);
            Assert.Equal(ConversationOperationStatus.NotFound,
                (await operations.GetAsync(otherId, other.Conversations, conversation.Id)).Status);
            Assert.Equal(ConversationOperationStatus.WorkspaceMismatch,
                (await operations.GetAsync(firstId, other.Conversations, conversation.Id)).Status);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task InvalidOrDamagedConversationIsRejectedWithoutPartialWrite()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var operations = new ConversationOperations();
            Assert.Equal(ConversationOperationStatus.Invalid,
                (await operations.SaveAsync(id, store.Conversations,
                    [new ConversationMessage(ConversationSpeaker.User, "unfinished")])).Status);
            Assert.Equal(ConversationOperationStatus.Invalid,
                (await operations.SaveAsync(id, store.Conversations,
                    [new ConversationMessage(ConversationSpeaker.User, new string('x', WorkspaceConversation.MaximumMessageLength + 1)),
                     new ConversationMessage(ConversationSpeaker.Assistant, "answer")])).Status);
            Assert.Equal(ConversationOperationStatus.Invalid,
                (await operations.SaveAsync(id, store.Conversations,
                    [new ConversationMessage(ConversationSpeaker.User, new string('\ud800', 1)),
                     new ConversationMessage(ConversationSpeaker.Assistant, "answer")])).Status);
            Assert.Equal(ConversationOperationStatus.WorkspaceMismatch,
                (await operations.SaveAsync(WorkspaceId.Create(), store.Conversations,
                    [new ConversationMessage(ConversationSpeaker.User, "question"),
                     new ConversationMessage(ConversationSpeaker.Assistant, "answer")])).Status);

            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COUNT(*) FROM workspace_values WHERE substr(key,1,length('chat.conversation.v1:'))='chat.conversation.v1:';";
                Assert.Equal(0L, (long)command.ExecuteScalar()!);
            }

            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:00000000000000000000000000000001");
                command.Parameters.AddWithValue("$value", "{ damaged json");
                command.ExecuteNonQuery();
            }
            var damaged = await operations.GetAsync(id, store.Conversations, "00000000000000000000000000000001");
            Assert.Equal(ConversationOperationStatus.Invalid, damaged.Status);
            Assert.Null(damaged.Conversation);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
