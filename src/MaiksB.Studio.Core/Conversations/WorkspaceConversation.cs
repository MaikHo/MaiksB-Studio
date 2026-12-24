using System.Buffers;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Conversations;

/// <summary>One explicitly saved, completed local conversation snapshot.</summary>
public sealed record WorkspaceConversation
{
    /// <summary>Maximum number of messages in one saved conversation.</summary>
    public const int MaximumMessages = 40;
    /// <summary>Maximum UTF-16 code units in one message.</summary>
    public const int MaximumMessageLength = 16_384;
    /// <summary>Maximum UTF-16 code units across all message contents.</summary>
    public const int MaximumTotalContentLength = 65_536;
    // System.Text.Json can expand each UTF-16 code unit to a six-character \uXXXX escape.
    // The remaining allowance covers at most 40 message objects plus fixed field/identity metadata.
    /// <summary>Maximum UTF-16 length of serialized conversation data, including JSON escaping.</summary>
    public const int MaximumSerializedJsonLength = MaximumTotalContentLength * 6 + 16_384;

    private WorkspaceConversation(string id, string workspaceId, DateTimeOffset createdAtUtc,
        IReadOnlyList<ConversationMessage> messages)
    {
        Id = id;
        WorkspaceId = workspaceId;
        CreatedAtUtc = createdAtUtc;
        Messages = messages;
    }

    /// <summary>Stable canonical UUID without separators.</summary>
    public string Id { get; }
    /// <summary>Workspace identity captured when the user explicitly saved this snapshot.</summary>
    public string WorkspaceId { get; }
    /// <summary>UTC creation time of this saved snapshot.</summary>
    public DateTimeOffset CreatedAtUtc { get; }
    /// <summary>Immutable, bounded messages ending in an assistant response.</summary>
    public IReadOnlyList<ConversationMessage> Messages { get; }

    /// <summary>Creates a new immutable snapshot after validating a completed user/assistant exchange.</summary>
    public static bool TryCreate(WorkspaceId workspaceId, IReadOnlyList<ConversationMessage>? messages,
        out WorkspaceConversation? conversation)
    {
        conversation = null;
        if (!MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(workspaceId.Value, out _) ||
            !TrySnapshotMessages(messages, out var snapshot) || !IsValidMessages(snapshot)) return false;
        conversation = new WorkspaceConversation(Guid.NewGuid().ToString("N"), workspaceId.Value,
            DateTimeOffset.UtcNow, snapshot);
        return true;
    }

    /// <summary>Reconstructs and validates a value read from the authoritative workspace database.</summary>
    public static bool TryCreateStored(string? id, string? workspaceId, long createdAtUtcTicks,
        IReadOnlyList<ConversationMessage>? messages, out WorkspaceConversation? conversation)
    {
        conversation = null;
        if (!IsCanonicalId(id) || !MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(workspaceId, out _) ||
            createdAtUtcTicks < DateTimeOffset.MinValue.UtcTicks || createdAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks ||
            !TrySnapshotMessages(messages, out var snapshot) || !IsValidMessages(snapshot)) return false;
        conversation = new WorkspaceConversation(id!, workspaceId!, new DateTimeOffset(createdAtUtcTicks, TimeSpan.Zero),
            snapshot);
        return true;
    }

    /// <summary>Serializes the validated snapshot for storage in its workspace's authoritative values.</summary>
    public string ToStorageJson() => JsonSerializer.Serialize(new StoredConversation(Id, WorkspaceId,
        CreatedAtUtc.UtcTicks, Messages));

    /// <summary>Parses and validates one authoritative stored conversation; malformed rows return false.</summary>
    public static bool TryParseStorageJson(string? json, out WorkspaceConversation? conversation)
    {
        conversation = null;
        if (string.IsNullOrEmpty(json) || json.Length > MaximumSerializedJsonLength) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !HasRequiredUniqueProperties(document.RootElement, "Id", "WorkspaceId", "CreatedAtUtcTicks", "Messages") ||
                !HasValidMessageArray(document.RootElement.GetProperty("Messages"))) return false;
            var stored = JsonSerializer.Deserialize<StoredConversation>(json);
            return stored is not null && TryCreateStored(stored.Id, stored.WorkspaceId,
                stored.CreatedAtUtcTicks, stored.Messages, out conversation);
        }
        catch (JsonException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    private static bool TrySnapshotMessages(IReadOnlyList<ConversationMessage>? messages,
        out IReadOnlyList<ConversationMessage> snapshot)
    {
        snapshot = Array.Empty<ConversationMessage>();
        if (messages is null) return false;
        try
        {
            var count = messages.Count;
            if (count is < 2 or > MaximumMessages) return false;
            var copy = new ConversationMessage[count];
            for (var index = 0; index < count; index++) copy[index] = messages[index];
            snapshot = Array.AsReadOnly(copy);
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
        catch (IndexOutOfRangeException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool HasValidMessageArray(JsonElement messages)
    {
        if (messages.ValueKind != JsonValueKind.Array || messages.GetArrayLength() is < 2 or > MaximumMessages)
            return false;
        foreach (var message in messages.EnumerateArray())
        {
            if (message.ValueKind != JsonValueKind.Object ||
                !HasRequiredUniqueProperties(message, "Speaker", "Content")) return false;
        }
        return true;
    }

    private static bool HasRequiredUniqueProperties(JsonElement value, params string[] requiredProperties)
    {
        var required = new HashSet<string>(requiredProperties, StringComparer.Ordinal);
        var observed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (required.Contains(property.Name) && !observed.Add(property.Name)) return false;
        }
        return required.SetEquals(observed);
    }

    private static bool IsValidMessages(IReadOnlyList<ConversationMessage> messages)
    {
        if (messages.Count is < 2 or > MaximumMessages || messages[0] is null ||
            messages[0].Speaker != ConversationSpeaker.User || messages[^1] is null ||
            messages[^1].Speaker != ConversationSpeaker.Assistant) return false;
        var total = 0;
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            if (message is null || message.Speaker != (i % 2 == 0 ? ConversationSpeaker.User : ConversationSpeaker.Assistant) ||
                string.IsNullOrWhiteSpace(message.Content) || message.Content.Length > MaximumMessageLength ||
                !HasValidUtf16(message.Content) ||
                message.Content.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t'))) return false;
            total += message.Content.Length;
            if (total > MaximumTotalContentLength) return false;
        }
        return true;
    }

    private static bool IsCanonicalId(string? id) => Guid.TryParseExact(id, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), id, StringComparison.Ordinal);

    private static bool HasValidUtf16(string value)
    {
        var remaining = value.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out var consumed) != OperationStatus.Done) return false;
            remaining = remaining[consumed..];
        }
        return true;
    }

    private sealed record StoredConversation(string Id, string WorkspaceId, long CreatedAtUtcTicks,
        IReadOnlyList<ConversationMessage> Messages);
}

/// <summary>Speaker identity for one plain-text saved conversation message.</summary>
public enum ConversationSpeaker
{
    /// <summary>Message explicitly entered by the user.</summary>
    User,
    /// <summary>Completed assistant response.</summary>
    Assistant
}

/// <summary>One bounded plain-text exchange message.</summary>
public sealed record ConversationMessage(ConversationSpeaker Speaker, string Content);
