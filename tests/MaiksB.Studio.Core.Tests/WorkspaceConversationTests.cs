using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class WorkspaceConversationTests
{
    [Fact]
    public void CreationValidatesTheExactSingleSnapshotFromChangingLists()
    {
        var workspaceId = WorkspaceId.Create();
        var creating = new ChangingConversationList();
        Assert.True(WorkspaceConversation.TryCreate(workspaceId, creating, out var conversation));
        Assert.Equal(new[] { ConversationSpeaker.User, ConversationSpeaker.Assistant },
            conversation!.Messages.Select(message => message.Speaker));
        Assert.Equal(new[] { 1, 1 }, creating.ReadCounts);

        var stored = new ChangingConversationList();
        Assert.True(WorkspaceConversation.TryCreateStored("00000000000000000000000000000001",
            workspaceId.Value, 0, stored, out var storedConversation));
        Assert.Equal(new[] { ConversationSpeaker.User, ConversationSpeaker.Assistant },
            storedConversation!.Messages.Select(message => message.Speaker));
        Assert.Equal(new[] { 1, 1 }, stored.ReadCounts);
    }

    [Fact]
    public void StoredJsonRequiresUniqueKnownFieldsAndRejectsTruncation()
    {
        Assert.True(WorkspaceConversation.TryCreate(WorkspaceId.Create(),
            [new(ConversationSpeaker.User, "q"), new(ConversationSpeaker.Assistant, "a")], out var conversation));
        var json = conversation!.ToStorageJson();
        Assert.False(WorkspaceConversation.TryParseStorageJson(
            json.Replace($"\"CreatedAtUtcTicks\":{conversation.CreatedAtUtc.UtcTicks},", "", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json.Replace("\"Speaker\":0,", "", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json.Replace("\"Id\":", "\"Id\":\"00000000000000000000000000000001\",\"Id\":", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json.Replace("\"Speaker\":0,", "\"Speaker\":0,\"Speaker\":1,", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json.Replace("\"CreatedAtUtcTicks\":", "\"CreatedAtUtcTicks\":0,\"CreatedAtUtcTicks\":", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json.Replace("\"Content\":\"q\"", "\"Content\":\"q\",\"Content\":\"other\"", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json.Replace("\"Speaker\":1", "\"Speaker\":2", StringComparison.Ordinal), out _));
        Assert.False(WorkspaceConversation.TryParseStorageJson(json[..^1], out _));
    }

    [Fact]
    public void UnknownJsonFieldsAreIgnoredForForwardCompatibility()
    {
        Assert.True(WorkspaceConversation.TryCreate(WorkspaceId.Create(),
            [new(ConversationSpeaker.User, "q"), new(ConversationSpeaker.Assistant, "a")], out var conversation));
        var json = conversation!.ToStorageJson().Replace("{\"Id\":", "{\"FutureField\":{\"value\":1},\"Id\":", StringComparison.Ordinal)
            .Replace("\"Speaker\":0,", "\"FutureMessageField\":true,\"Speaker\":0,", StringComparison.Ordinal);
        Assert.True(WorkspaceConversation.TryParseStorageJson(json, out var parsed));
        Assert.Equal(conversation.Messages, parsed!.Messages);
    }

    [Fact]
    public void MaximumMessageCountIsAcceptedAndTheNextMessageIsRejected()
    {
        var workspaceId = WorkspaceId.Create();
        var maximum = Enumerable.Range(0, WorkspaceConversation.MaximumMessages)
            .Select(index => new ConversationMessage(index % 2 == 0 ? ConversationSpeaker.User : ConversationSpeaker.Assistant,
                index % 2 == 0 ? "q" : "a")).ToArray();
        Assert.True(WorkspaceConversation.TryCreate(workspaceId, maximum, out var conversation));
        Assert.Equal(WorkspaceConversation.MaximumMessages, conversation!.Messages.Count);
        Assert.False(WorkspaceConversation.TryCreate(workspaceId,
            [.. maximum, new ConversationMessage(ConversationSpeaker.User, "q")], out _));
    }

    private sealed class ChangingConversationList : IReadOnlyList<ConversationMessage>
    {
        private readonly int[] _reads = new int[2];
        public int Count => 2;
        public int[] ReadCounts => _reads.ToArray();
        public ConversationMessage this[int index]
        {
            get
            {
                if ((uint)index >= 2) throw new ArgumentOutOfRangeException(nameof(index));
                var read = ++_reads[index];
                var firstSnapshot = index == 0 ? ConversationSpeaker.User : ConversationSpeaker.Assistant;
                var speaker = read <= 2 ? firstSnapshot :
                    firstSnapshot == ConversationSpeaker.User ? ConversationSpeaker.Assistant : ConversationSpeaker.User;
                return new ConversationMessage(speaker, index == 0 ? "q" : "a");
            }
        }

        public IEnumerator<ConversationMessage> GetEnumerator()
        {
            for (var index = 0; index < Count; index++) yield return this[index];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
