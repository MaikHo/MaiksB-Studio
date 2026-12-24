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

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DeleteIsWorkspaceBoundSnapshotExactAndCancellationSafe()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-" + Guid.NewGuid().ToString("N"));
        var snapshotRoot = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(snapshotRoot);
        try
        {
            var workspaceId = WorkspaceId.Create();
            var otherId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, workspaceId);
            var other = await WorkspaceStore.OpenAsync(root, otherId);
            var operations = new ConversationOperations();
            var saved = await operations.SaveAsync(workspaceId, store.Conversations,
                [new(ConversationSpeaker.User, "synthetic selected"),
                 new(ConversationSpeaker.Assistant, "synthetic answer")]);
            var snapshot = Assert.IsType<WorkspaceConversation>(saved.Conversation);

            Assert.Equal(ConversationOperationStatus.WorkspaceMismatch,
                await operations.DeleteAsync(workspaceId, other.Conversations, snapshot));
            Assert.Equal(ConversationOperationStatus.WorkspaceMismatch,
                await operations.DeleteAsync(otherId, store.Conversations, snapshot));

            using (var cancelledBefore = new CancellationTokenSource())
            {
                cancelledBefore.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.DeleteAsync(
                    workspaceId, store.Conversations, snapshot, cancelledBefore.Token));
            }
            Assert.Equal(ConversationOperationStatus.Completed,
                (await operations.GetAsync(workspaceId, store.Conversations, snapshot.Id)).Status);

            using (var cancelledAfterDeleteStatement = new CancellationTokenSource())
            {
                store.ConversationDeleteBeforeCommitOverride = cancelledAfterDeleteStatement.Cancel;
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operations.DeleteAsync(
                    workspaceId, store.Conversations, snapshot, cancelledAfterDeleteStatement.Token));
                store.ConversationDeleteBeforeCommitOverride = null;
            }
            Assert.Equal(ConversationOperationStatus.Completed,
                (await operations.GetAsync(workspaceId, store.Conversations, snapshot.Id)).Status);

            var postCommitSaved = await operations.SaveAsync(workspaceId, store.Conversations,
                [new(ConversationSpeaker.User, "synthetic cancel after commit"),
                 new(ConversationSpeaker.Assistant, "committed before cancellation")]);
            var postCommitSnapshot = postCommitSaved.Conversation!;
            using (var cancelledAfterCommit = new CancellationTokenSource())
            {
                store.ConversationDeleteAfterCommitOverride = cancelledAfterCommit.Cancel;
                Assert.Equal(ConversationOperationStatus.Completed, await operations.DeleteAsync(
                    workspaceId, store.Conversations, postCommitSnapshot, cancelledAfterCommit.Token));
                store.ConversationDeleteAfterCommitOverride = null;
            }
            Assert.Equal(ConversationOperationStatus.NotFound,
                (await operations.GetAsync(workspaceId, store.Conversations, postCommitSnapshot.Id)).Status);

            var withUnknownField = await operations.SaveAsync(workspaceId, store.Conversations,
                [new(ConversationSpeaker.User, "synthetic future field"),
                 new(ConversationSpeaker.Assistant, "still parseable")]);
            var unknownFieldSnapshot = withUnknownField.Conversation!;
            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                command.Parameters.AddWithValue("$value", unknownFieldSnapshot.ToStorageJson()[..^1] + ",\"futureField\":\"synthetic\"}");
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + unknownFieldSnapshot.Id);
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            var tolerantRead = await operations.GetAsync(workspaceId, store.Conversations, unknownFieldSnapshot.Id);
            Assert.Equal(ConversationOperationStatus.Completed, tolerantRead.Status);
            Assert.Equal(unknownFieldSnapshot.Id, tolerantRead.Conversation!.Id);
            Assert.Equal(unknownFieldSnapshot.WorkspaceId, tolerantRead.Conversation.WorkspaceId);
            Assert.Equal(unknownFieldSnapshot.CreatedAtUtc, tolerantRead.Conversation.CreatedAtUtc);
            Assert.Equal(unknownFieldSnapshot.Messages, tolerantRead.Conversation.Messages);
            Assert.Equal(ConversationOperationStatus.Conflict,
                await operations.DeleteAsync(workspaceId, store.Conversations, unknownFieldSnapshot));
            Assert.Equal(ConversationOperationStatus.Completed,
                (await operations.GetAsync(workspaceId, store.Conversations, unknownFieldSnapshot.Id)).Status);

            var secondSaved = await operations.SaveAsync(workspaceId, store.Conversations,
                [new(ConversationSpeaker.User, "synthetic keep"),
                 new(ConversationSpeaker.Assistant, "still saved")]);
            var second = secondSaved.Conversation!;
            var changed = WorkspaceConversation.TryCreateStored(second.Id, workspaceId.Value,
                second.CreatedAtUtc.UtcTicks + 1,
                [new(ConversationSpeaker.User, "synthetic changed"),
                 new(ConversationSpeaker.Assistant, "replacement")], out var replacement);
            Assert.True(changed);
            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                command.Parameters.AddWithValue("$value", replacement!.ToStorageJson());
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + second.Id);
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            Assert.Equal(ConversationOperationStatus.Conflict,
                await operations.DeleteAsync(workspaceId, store.Conversations, second));
            Assert.Equal(ConversationOperationStatus.Completed,
                await operations.DeleteAsync(workspaceId, store.Conversations, snapshot));
            Assert.Equal(ConversationOperationStatus.NotFound,
                await operations.DeleteAsync(workspaceId, store.Conversations, snapshot));
            Assert.Equal(ConversationOperationStatus.Completed,
                (await operations.GetAsync(workspaceId, store.Conversations, second.Id)).Status);

            var snapshotPath = Path.Combine(snapshotRoot, "synthetic-conversation-snapshot.sqlite");
            var snapshotResult = await ((IWorkspaceSnapshotStore)store).CreateSnapshotAsync(workspaceId.Value,
                snapshotPath, CancellationToken.None);
            Assert.Equal(WorkspaceSnapshotStatus.Created, snapshotResult.Status);
            WorkspaceDatabaseFiles.ValidateWorkspaceSnapshotReadOnly(snapshotPath, workspaceId);
            using var snapshotConnection = SqliteTestConnectionFactory.Open(snapshotPath);
            using var snapshotCommand = snapshotConnection.CreateCommand();
            snapshotCommand.CommandText = "SELECT COUNT(*) FROM workspace_values WHERE key=$key;";
            snapshotCommand.Parameters.AddWithValue("$key", "chat.conversation.v1:" + second.Id);
            Assert.Equal(1L, (long)snapshotCommand.ExecuteScalar()!);
            snapshotCommand.Parameters["$key"].Value = "chat.conversation.v1:" + snapshot.Id;
            Assert.Equal(0L, (long)snapshotCommand.ExecuteScalar()!);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(snapshotRoot, recursive: true);
        }
    }
}
