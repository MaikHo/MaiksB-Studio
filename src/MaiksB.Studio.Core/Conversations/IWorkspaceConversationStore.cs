namespace MaiksB.Studio.Core.Conversations;

/// <summary>Workspace-bound capability for explicitly saving and reading completed conversations.</summary>
public interface IWorkspaceConversationStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }
    /// <summary>Inserts a new conversation snapshot without replacing an existing value.</summary>
    Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken = default);
    /// <summary>Reads bounded stored JSON for one canonical ID; null means missing, empty means the stored row was rejected.</summary>
    Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken = default);
    /// <summary>Deletes only the exact saved snapshot supplied from this workspace; reports missing or changed values.</summary>
    Task<ConversationDeleteStoreStatus> DeleteConversationAsync(WorkspaceConversation snapshot,
        CancellationToken cancellationToken = default);
}

/// <summary>Atomic result of comparing and deleting one conversation snapshot.</summary>
public enum ConversationDeleteStoreStatus
{
    /// <summary>The exact selected snapshot was deleted and the transaction committed.</summary>
    Deleted,
    /// <summary>No value with the selected conversation ID existed in this workspace.</summary>
    NotFound,
    /// <summary>A value existed but did not match the supplied snapshot.</summary>
    Conflict
}
