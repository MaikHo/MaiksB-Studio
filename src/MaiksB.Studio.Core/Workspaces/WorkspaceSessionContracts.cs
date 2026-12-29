using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Notes;
using MaiksB.Studio.Core.Conversations;

namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Signals that the host retired this workspace before derived-index transaction admission.</summary>
public sealed class WorkspaceOwnerRetiredException : Exception
{
    /// <summary>Creates the safe owner-retirement result used by workspace-bound derived-index adapters.</summary>
    public WorkspaceOwnerRetiredException() : base("The workspace owner no longer accepts derived-index writes.") { }
}

/// <summary>Workspace-bound reader for current source grants.</summary>
public interface IWorkspaceSourceGrantReader
{
    /// <summary>Opaque identity of this reader's workspace.</summary>
    string WorkspaceId { get; }

    /// <summary>Reads all enabled and disabled source grants for the explicitly named workspace.</summary>
    Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken);
}

/// <summary>Workspace-bound read and derived-index boundary used by source reconciliation.</summary>
public interface IWorkspaceReconciliationSession : IWorkspaceSourceGrantReader, ISourceIndexer { }

/// <summary>Workspace-bound persistence session, exposing only application contracts to its host.</summary>
public interface IWorkspaceSession : ISearchIndex, IWorkspaceReconciliationSession, ISourceGrantStore
{
    /// <summary>Opaque identity of this workspace session and its resource owner.</summary>
    string Id { get; }

    /// <summary>Exposes explicit, workspace-bound completed conversation storage.</summary>
    IWorkspaceConversationStore Conversations => this as IWorkspaceConversationStore ??
        throw new NotSupportedException("Diese Workspace-Sitzung stellt keine Gesprächsspeicherung bereit.");

    /// <summary>Exposes this session's separate authoritative note capability.</summary>
    IWorkspaceNoteStore Notes => this as IWorkspaceNoteStore ??
        throw new NotSupportedException("Diese Workspace-Sitzung stellt keine Notizpersistenz bereit.");

    /// <summary>Exposes this session's explicit Markdown export capability for authoritative notes.</summary>
    IWorkspaceNoteMarkdownExportStore NoteMarkdownExport => this as IWorkspaceNoteMarkdownExportStore ??
        throw new NotSupportedException("Diese Workspace-Sitzung stellt keinen Markdown-Notizexport bereit.");

    /// <summary>Exposes this session's explicit workspace snapshot capability.</summary>
    IWorkspaceSnapshotStore SnapshotStore => this as IWorkspaceSnapshotStore ??
        throw new NotSupportedException("Diese Workspace-Sitzung stellt keine Snapshot-Funktion bereit.");

    /// <inheritdoc />
    string IWorkspaceSourceGrantReader.WorkspaceId => Id;

    /// <inheritdoc />
    Task<IReadOnlyList<SourceGrant>> IWorkspaceSourceGrantReader.ReadSourceGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => ((ISourceGrantStore)this).GetSourceGrantsAsync(workspaceId, cancellationToken);

    /// <inheritdoc />
    async Task<IReadOnlyCollection<SearchGrantVersion>> ISearchIndex.GetEnabledSearchGrantsAsync(
        string workspaceId, CancellationToken cancellationToken)
    {
        if (!string.Equals(Id, workspaceId, StringComparison.Ordinal)) throw new SearchWorkspaceMismatchException();
        var grants = await ((IWorkspaceSourceGrantReader)this).ReadSourceGrantsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return grants.Where(grant => grant.IsEnabled)
            .Select(grant => new SearchGrantVersion(grant.SourceId, grant.Generation)).ToArray();
    }

    /// <summary>Reads source IDs with rows in the derived index for this explicitly bound workspace.</summary>
    Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default);

    /// <summary>Disables one authoritative source grant.</summary>
    Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default);

    /// <summary>Removes derived records following a committed source disable.</summary>
    Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default);

    /// <summary>Saves a reference only if this session and its active source grant still authorize it.</summary>
    Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default);

    /// <summary>Lists references stored in this explicitly bound workspace.</summary>
    Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default);

    /// <summary>Removes one reference from this workspace; removal remains possible after source revocation.</summary>
    Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default);

}

/// <summary>Workspace-bound capability for creating an explicit local snapshot of authoritative state.</summary>
public interface IWorkspaceSnapshotStore
{
    /// <summary>Identity of the workspace represented by this snapshot capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Creates a validated snapshot at the caller-selected local destination.</summary>
    Task<WorkspaceSnapshotResult> CreateSnapshotAsync(string workspaceId, string destinationPath,
        CancellationToken cancellationToken);
}

/// <summary>Safe outcome of an explicit workspace snapshot request.</summary>
public enum WorkspaceSnapshotStatus
{
    /// <summary>Snapshot was completely copied, validated and published.</summary>
    Created,
    /// <summary>The selected identity did not match the bound workspace capability.</summary>
    WorkspaceMismatch,
    /// <summary>The destination already existed and was left unchanged.</summary>
    DestinationExists,
    /// <summary>The selected destination is inside the application's managed workspace persistence root.</summary>
    DestinationNotAllowed,
    /// <summary>Cancellation was observed before publication.</summary>
    Cancelled,
    /// <summary>The snapshot could not be safely created or published.</summary>
    Failed
}

/// <summary>Snapshot outcome; contains no file contents or raw adapter error.</summary>
public sealed record WorkspaceSnapshotResult(WorkspaceSnapshotStatus Status);

/// <summary>Coordinates an explicit snapshot request against the selected workspace capability.</summary>
public sealed class CreateWorkspaceSnapshot
{
    /// <summary>Creates a snapshot only when the supplied capability is bound to the selected workspace.</summary>
    public Task<WorkspaceSnapshotResult> ExecuteAsync(WorkspaceId selectedWorkspace,
        IWorkspaceSnapshotStore snapshotStore, string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshotStore);
        if (!string.Equals(selectedWorkspace.Value, snapshotStore.WorkspaceId, StringComparison.Ordinal))
            return Task.FromResult(new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.WorkspaceMismatch));
        return snapshotStore.CreateSnapshotAsync(selectedWorkspace.Value, destinationPath, cancellationToken);
    }
}

/// <summary>Opens the separated SQLite files for the explicit identity resolved by the application workflow.</summary>
public interface IWorkspaceSessionFactory
{
    /// <summary>Opens the workspace and index stores bound to the supplied identity.</summary>
    Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken);
}
