using System.Text.Json;
using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

/// <summary>Verifies explicit, bounded JSON export of one validated authoritative conversation.</summary>
public sealed class WorkspaceConversationExportTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExplicitExportReturnsOnlyValidatedSelectedConversationWithoutSideEffects()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var otherId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var other = await WorkspaceStore.OpenAsync(root, otherId);
            var messages = new[]
            {
                new ConversationMessage(ConversationSpeaker.User, "Frage: café 🙂"),
                new ConversationMessage(ConversationSpeaker.Assistant, "Antwort: geprüft")
            };
            var operations = new ConversationOperations();
            var saved = await operations.SaveAsync(id, store.Conversations, messages);
            var conversationId = saved.Conversation!.Id;

            var exported = await operations.ExportJsonAsync(id, store.Conversations, conversationId);
            Assert.Equal(ConversationOperationStatus.Completed, exported.Status);
            Assert.NotNull(exported.JsonPayload);
            using (var json = JsonDocument.Parse(exported.JsonPayload!))
            {
                var rootElement = json.RootElement;
                Assert.Equal(conversationId, rootElement.GetProperty("Id").GetString());
                Assert.Equal(id.Value, rootElement.GetProperty("WorkspaceId").GetString());
                Assert.Equal(2, rootElement.GetProperty("Messages").GetArrayLength());
                Assert.Equal("Frage: café 🙂", rootElement.GetProperty("Messages")[0].GetProperty("Content").GetString());
                Assert.Equal("Antwort: geprüft", rootElement.GetProperty("Messages")[1].GetProperty("Content").GetString());
                Assert.Equal(4, rootElement.EnumerateObject().Count());
            }
            Assert.Equal(messages, (await operations.GetAsync(id, store.Conversations, conversationId)).Conversation!.Messages);

            Assert.Equal(ConversationOperationStatus.NotFound,
                (await operations.ExportJsonAsync(id, store.Conversations, Guid.NewGuid().ToString("N"))).Status);
            Assert.Equal(ConversationOperationStatus.WorkspaceMismatch,
                (await operations.ExportJsonAsync(otherId, store.Conversations, conversationId)).Status);
            Assert.Equal(ConversationOperationStatus.NotFound,
                (await operations.ExportJsonAsync(otherId, other.Conversations, conversationId)).Status);

            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE workspace_values SET value=$value WHERE key=$key;";
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + conversationId);
                command.Parameters.AddWithValue("$value", saved.Conversation.ToStorageJson().Replace("\"Messages\":", "\"PrivateUnknownField\":\"do-not-export\",\"Messages\":"));
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            var sanitized = await operations.ExportJsonAsync(id, store.Conversations, conversationId);
            Assert.Equal(ConversationOperationStatus.Completed, sanitized.Status);
            Assert.DoesNotContain("PrivateUnknownField", sanitized.JsonPayload, StringComparison.Ordinal);
            Assert.DoesNotContain("do-not-export", sanitized.JsonPayload, StringComparison.Ordinal);
            Assert.Equal(messages, (await operations.GetAsync(id, store.Conversations, conversationId)).Conversation!.Messages);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExportRejectsDamagedStoredValueWithoutPayloadOrMutation()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            const string conversationId = "00000000000000000000000000000001";
            const string damaged = "{ damaged json";
            using (var connection = SqliteTestConnectionFactory.Open(store.WorkspaceFilePath))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO workspace_values(key,value) VALUES($key,$value);";
                command.Parameters.AddWithValue("$key", "chat.conversation.v1:" + conversationId);
                command.Parameters.AddWithValue("$value", damaged);
                command.ExecuteNonQuery();
            }
            var result = await new ConversationOperations().ExportJsonAsync(id, store.Conversations, conversationId);
            Assert.Equal(ConversationOperationStatus.Invalid, result.Status);
            Assert.Null(result.JsonPayload);
            Assert.Equal(damaged, await store.GetAsync("chat.conversation.v1:" + conversationId));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExportPreservesUnicodeAtExistingMaximumLimits()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaiksB-conversation-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(root, id);
            var content = new string('<', WorkspaceConversation.MaximumMessageLength - 3) + "é🙂";
            var messages = new[]
            {
                new ConversationMessage(ConversationSpeaker.User, content),
                new ConversationMessage(ConversationSpeaker.Assistant, content),
                new ConversationMessage(ConversationSpeaker.User, content),
                new ConversationMessage(ConversationSpeaker.Assistant, content)
            };
            var operations = new ConversationOperations();
            var saved = await operations.SaveAsync(id, store.Conversations, messages);
            Assert.Equal(ConversationOperationStatus.Completed, saved.Status);
            var exported = await operations.ExportJsonAsync(id, store.Conversations, saved.Conversation!.Id);
            Assert.Equal(ConversationOperationStatus.Completed, exported.Status);
            Assert.True(exported.JsonPayload!.Length <= WorkspaceConversation.MaximumTotalContentLength * 6 + 16_384);
            var roundTrip = JsonDocument.Parse(exported.JsonPayload);
            Assert.Equal(content, roundTrip.RootElement.GetProperty("Messages")[3].GetProperty("Content").GetString());
            Assert.Equal(4, roundTrip.RootElement.GetProperty("Messages").GetArrayLength());
            roundTrip.Dispose();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExportAlreadyCancelledDoesNotReadCapability()
    {
        var capability = new DelayedConversationCapability(WorkspaceId.Create().Value);
        capability.CompleteRead(null);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ConversationOperations().ExportJsonAsync(WorkspaceId.Parse(capability.WorkspaceId), capability,
                "00000000000000000000000000000001", cancellation.Token));

        Assert.Equal(0, capability.ReadCount);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ExportCancellationDuringCapabilityReadCannotPublishPayload()
    {
        var workspace = WorkspaceId.Create();
        Assert.True(WorkspaceConversation.TryCreate(workspace,
            [new ConversationMessage(ConversationSpeaker.User, "synthetic question café"),
             new ConversationMessage(ConversationSpeaker.Assistant, "synthetic answer 🙂")], out var conversation));
        var capability = new DelayedConversationCapability(workspace.Value);
        using var cancellation = new CancellationTokenSource();
        var export = new ConversationOperations().ExportJsonAsync(workspace, capability, conversation!.Id,
            cancellation.Token);

        await capability.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        capability.CompleteRead(conversation.ToStorageJson());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => export);
        Assert.Equal(1, capability.ReadCount);
    }

    private sealed class DelayedConversationCapability(string workspaceId) : IWorkspaceConversationStore
    {
        private readonly TaskCompletionSource<string?> _read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _readCount;

        public string WorkspaceId { get; } = workspaceId;
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ReadCount => Volatile.Read(ref _readCount);

        public Task<bool> SaveConversationAsync(WorkspaceConversation conversation,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected write.");

        public Task<string?> GetConversationJsonAsync(string conversationId,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _readCount);
            ReadStarted.TrySetResult();
            return _read.Task;
        }

        public Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected delete.");

        public void CompleteRead(string? json) => _read.TrySetResult(json);
    }
}
