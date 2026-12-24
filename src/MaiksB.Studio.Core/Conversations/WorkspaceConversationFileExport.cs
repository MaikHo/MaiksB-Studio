using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Conversations;

/// <summary>Workspace-bound capability to publish one explicitly selected saved conversation as JSON.</summary>
public interface IWorkspaceConversationFileExportStore
{
    /// <summary>Identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Revalidates the selected snapshot and publishes it without replacing the destination.</summary>
    Task<ConversationFileExportStatus> ExportConversationFileAsync(WorkspaceConversation snapshot,
        string destinationPath, CancellationToken cancellationToken);
}

/// <summary>Outcome of an explicit local conversation export. No paths or raw adapter errors are exposed.</summary>
public enum ConversationFileExportStatus
{
    /// <summary>Complete file published.</summary>
    Exported,
    /// <summary>Workspace or capability does not match the selected snapshot.</summary>
    WorkspaceMismatch,
    /// <summary>The selected conversation is missing.</summary>
    NotFound,
    /// <summary>The stored conversation differs from the selected snapshot.</summary>
    Conflict,
    /// <summary>The destination already exists and was left untouched.</summary>
    DestinationExists,
    /// <summary>Destination is a known source, managed data or an explicitly unsupported network path.</summary>
    DestinationNotAllowed,
    /// <summary>Cancellation was observed before publication.</summary>
    Cancelled,
    /// <summary>The stored value, destination or local operation is invalid.</summary>
    Failed
}

/// <summary>Explicit export of the exact snapshot displayed in one selected workspace.</summary>
public sealed class ExportWorkspaceConversationFile
{
    /// <summary>Checks the capability and selected identity before delegating the local operation.</summary>
    public Task<ConversationFileExportStatus> ExecuteAsync(WorkspaceId workspace,
        IWorkspaceConversationFileExportStore store, WorkspaceConversation snapshot,
        string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(workspace.Value, store.WorkspaceId, StringComparison.Ordinal) ||
            !string.Equals(workspace.Value, snapshot.WorkspaceId, StringComparison.Ordinal))
            return Task.FromResult(ConversationFileExportStatus.WorkspaceMismatch);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(ConversationFileExportStatus.Cancelled);
        return store.ExportConversationFileAsync(snapshot, destinationPath, cancellationToken);
    }
}
