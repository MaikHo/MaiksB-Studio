using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;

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

    /// <inheritdoc />
    string IWorkspaceSourceGrantReader.WorkspaceId => Id;

    /// <inheritdoc />
    Task<IReadOnlyList<SourceGrant>> IWorkspaceSourceGrantReader.ReadSourceGrantsAsync(string workspaceId,
        CancellationToken cancellationToken) => ((ISourceGrantStore)this).GetSourceGrantsAsync(workspaceId, cancellationToken);

    /// <summary>Reads source IDs with rows in the derived index for this explicitly bound workspace.</summary>
    Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default);

    /// <summary>Disables one authoritative source grant.</summary>
    Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default);

    /// <summary>Removes derived records following a committed source disable.</summary>
    Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default);
}

/// <summary>Opens the separated SQLite files for the explicit identity resolved by the application workflow.</summary>
public interface IWorkspaceSessionFactory
{
    /// <summary>Opens the workspace and index stores bound to the supplied identity.</summary>
    Task<IWorkspaceSession> OpenAsync(string root, WorkspaceId id, CancellationToken cancellationToken);
}
