namespace MaiksB.Studio.Core.Conversations;

/// <summary>Workspace-bound capability for explicitly saving and reading completed conversations.</summary>
public interface IWorkspaceConversationStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }
    /// <summary>Inserts a new conversation snapshot without replacing an existing value.</summary>
    Task<bool> SaveConversationAsync(WorkspaceConversation conversation, CancellationToken cancellationToken = default);
    /// <summary>Reads the stored JSON for one canonical conversation ID, or null when it does not exist.</summary>
    Task<string?> GetConversationJsonAsync(string conversationId, CancellationToken cancellationToken = default);
}
