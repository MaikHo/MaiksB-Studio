using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Conversations;

/// <summary>Coordinates explicit save and read operations against one selected workspace capability.</summary>
public sealed class ConversationOperations
{
    /// <summary>Saves a bounded completed conversation only after selection and capability identities match.</summary>
    public async Task<ConversationSaveResult> SaveAsync(WorkspaceId selectedWorkspace,
        IWorkspaceConversationStore store, IReadOnlyList<ConversationMessage>? messages,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new(ConversationOperationStatus.WorkspaceMismatch, null);
        if (!WorkspaceConversation.TryCreate(selectedWorkspace, messages, out var conversation))
            return new(ConversationOperationStatus.Invalid, null);
        var saved = await store.SaveConversationAsync(conversation!, cancellationToken).ConfigureAwait(false);
        return new(saved ? ConversationOperationStatus.Completed : ConversationOperationStatus.Conflict,
            saved ? conversation : null);
    }

    /// <summary>Reads one previously saved conversation by stable identity from the selected workspace.</summary>
    public async Task<ConversationReadResult> GetAsync(WorkspaceId selectedWorkspace,
        IWorkspaceConversationStore store, string conversationId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Matches(selectedWorkspace, store)) return new(ConversationOperationStatus.WorkspaceMismatch, null);
        if (!Guid.TryParseExact(conversationId, "N", out var parsedId) ||
            !string.Equals(parsedId.ToString("N"), conversationId, StringComparison.Ordinal))
            return new(ConversationOperationStatus.NotFound, null);
        var json = await store.GetConversationJsonAsync(conversationId, cancellationToken).ConfigureAwait(false);
        if (json is null) return new(ConversationOperationStatus.NotFound, null);
        if (!WorkspaceConversation.TryParseStorageJson(json, out var conversation) ||
            !string.Equals(conversation!.WorkspaceId, selectedWorkspace.Value, StringComparison.Ordinal) ||
            !string.Equals(conversation.Id, conversationId, StringComparison.Ordinal))
            return new(ConversationOperationStatus.Invalid, null);
        return new(ConversationOperationStatus.Completed, conversation);
    }

    /// <summary>Returns a bounded JSON payload for one explicitly selected, validated saved conversation.</summary>
    public async Task<ConversationExportResult> ExportJsonAsync(WorkspaceId selectedWorkspace,
        IWorkspaceConversationStore store, string conversationId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var read = await GetAsync(selectedWorkspace, store, conversationId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var payload = read.Conversation?.ToStorageJson();
        cancellationToken.ThrowIfCancellationRequested();
        return new(read.Status, payload);
    }

    /// <summary>Deletes one explicitly selected saved snapshot only while its exact validated value still matches.</summary>
    public async Task<ConversationOperationStatus> DeleteAsync(WorkspaceId selectedWorkspace,
        IWorkspaceConversationStore store, WorkspaceConversation snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!Matches(selectedWorkspace, store) ||
            !string.Equals(snapshot.WorkspaceId, selectedWorkspace.Value, StringComparison.Ordinal))
            return ConversationOperationStatus.WorkspaceMismatch;
        if (!WorkspaceConversation.TryCreateStored(snapshot.Id, snapshot.WorkspaceId,
                snapshot.CreatedAtUtc.UtcTicks, snapshot.Messages, out var validated) ||
            !string.Equals(validated!.ToStorageJson(), snapshot.ToStorageJson(), StringComparison.Ordinal))
            return ConversationOperationStatus.Invalid;
        cancellationToken.ThrowIfCancellationRequested();
        var result = await store.DeleteConversationAsync(validated, cancellationToken).ConfigureAwait(false);
        return result switch
        {
            ConversationDeleteStoreStatus.Deleted => ConversationOperationStatus.Completed,
            ConversationDeleteStoreStatus.NotFound => ConversationOperationStatus.NotFound,
            _ => ConversationOperationStatus.Conflict
        };
    }

    private static bool Matches(WorkspaceId selectedWorkspace, IWorkspaceConversationStore store) =>
        string.Equals(selectedWorkspace.Value, store.WorkspaceId, StringComparison.Ordinal);
}

/// <summary>Safe status for one explicit conversation save or read.</summary>
public enum ConversationOperationStatus
{
    /// <summary>The explicit operation succeeded.</summary>
    Completed,
    /// <summary>The selected workspace differs from the capability workspace.</summary>
    WorkspaceMismatch,
    /// <summary>The requested or stored conversation is malformed or outside its limits.</summary>
    Invalid,
    /// <summary>No conversation with the supplied stable identity exists in this workspace.</summary>
    NotFound,
    /// <summary>The stable identity already belongs to a saved conversation.</summary>
    Conflict
}

/// <summary>Result of an explicit conversation save.</summary>
public sealed record ConversationSaveResult(ConversationOperationStatus Status, WorkspaceConversation? Conversation);

/// <summary>Result of reopening a stored conversation snapshot.</summary>
public sealed record ConversationReadResult(ConversationOperationStatus Status, WorkspaceConversation? Conversation);

/// <summary>Result of an explicit read-only JSON export.</summary>
public sealed record ConversationExportResult(ConversationOperationStatus Status, string? JsonPayload);
