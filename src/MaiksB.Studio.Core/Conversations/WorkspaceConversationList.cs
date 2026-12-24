using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Conversations;

/// <summary>One saved conversation's bounded metadata, never its conversation text.</summary>
public sealed record ConversationListEntry(string Id, DateTimeOffset CreatedAtUtc, int MessageCount);

/// <summary>Result of an explicit read of one stable ID-ordered page.</summary>
public enum ConversationListStatus
{
    /// <summary>A validated page, possibly empty.</summary>
    Completed,
    /// <summary>The selected workspace and storage capability differ.</summary>
    WorkspaceMismatch,
    /// <summary>The cursor or returned storage data was invalid.</summary>
    Invalid
}

/// <summary>One bounded list page. NextCursor is the last returned ID only when another page is available.</summary>
public sealed record ConversationListPage(ConversationListStatus Status,
    IReadOnlyList<ConversationListEntry> Entries, string? NextCursor);

/// <summary>Workspace-bound capability that lists metadata for explicitly saved conversations.</summary>
public interface IWorkspaceConversationListStore
{
    /// <summary>Identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Lists at most PageSize validated entries after an optional canonical opaque ID.</summary>
    Task<ConversationListPage> ListConversationsAsync(string? afterId, CancellationToken cancellationToken);
}

/// <summary>Checks the list capability and the bounded page contract before exposing metadata to presentation.</summary>
public sealed class ListWorkspaceConversations
{
    /// <summary>Maximum number of conversations in a single page.</summary>
    public const int PageSize = 50;

    /// <summary>Lists metadata only; does not open or modify a conversation.</summary>
    public async Task<ConversationListPage> ExecuteAsync(WorkspaceId workspace,
        IWorkspaceConversationListStore store, string? afterId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!WorkspaceId.TryParse(workspace.Value, out _) ||
            !string.Equals(workspace.Value, store.WorkspaceId, StringComparison.Ordinal))
            return Failure(ConversationListStatus.WorkspaceMismatch);
        if (afterId is not null && !IsCanonicalId(afterId)) return Failure(ConversationListStatus.Invalid);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await store.ListConversationsAsync(afterId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (result.Status != ConversationListStatus.Completed) return Failure(result.Status);
        if (result.Entries is null || result.Entries.Count > PageSize) return Failure(ConversationListStatus.Invalid);
        var entries = new ConversationListEntry[result.Entries.Count];
        for (var index = 0; index < entries.Length; index++) entries[index] = result.Entries[index];
        var previous = afterId;
        foreach (var entry in entries)
        {
            if (entry is null || !IsCanonicalId(entry.Id) ||
                (previous is not null && StringComparer.Ordinal.Compare(previous, entry.Id) >= 0) ||
                entry.CreatedAtUtc.Offset != TimeSpan.Zero ||
                entry.MessageCount is < 2 or > WorkspaceConversation.MaximumMessages ||
                entry.MessageCount % 2 != 0)
                return Failure(ConversationListStatus.Invalid);
            previous = entry.Id;
        }
        if (result.NextCursor is not null &&
            (entries.Length != PageSize || !string.Equals(result.NextCursor, previous, StringComparison.Ordinal)))
            return Failure(ConversationListStatus.Invalid);
        return new(ConversationListStatus.Completed, Array.AsReadOnly(entries), result.NextCursor);
    }

    private static bool IsCanonicalId(string? value) => Guid.TryParseExact(value, "N", out var id) &&
        string.Equals(id.ToString("N"), value, StringComparison.Ordinal);

    private static ConversationListPage Failure(ConversationListStatus status) => new(status, [], null);
}
