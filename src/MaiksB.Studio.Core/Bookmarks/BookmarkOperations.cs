using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Bookmarks;

/// <summary>UI-independent operations for references in one explicitly active workspace session.</summary>
public sealed class BookmarkOperations
{
    /// <summary>Saves a captured document reference after checking the active workspace and current source grant.</summary>
    public Task<BookmarkSaveStatus> AddAsync(WorkspaceId activeWorkspace, IWorkspaceSession session,
        BookmarkReference reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(reference);
        if (!WorkspaceMatches(activeWorkspace, session) || reference.WorkspaceId != activeWorkspace)
            return Task.FromResult(BookmarkSaveStatus.WorkspaceMismatch);
        return session.SaveBookmarkAsync(reference, cancellationToken);
    }

    /// <summary>Lists references only for the currently active and matching workspace session.</summary>
    public Task<BookmarkListResult> ListAsync(WorkspaceId activeWorkspace, IWorkspaceSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session))
            return Task.FromResult(new BookmarkListResult(BookmarkListStatus.WorkspaceMismatch, Array.Empty<BookmarkReference>()));
        return ListFromSessionAsync(activeWorkspace, session, cancellationToken);
    }

    /// <summary>Removes one reference from the active workspace, including when its source was revoked.</summary>
    public Task<BookmarkRemoveStatus> RemoveAsync(WorkspaceId activeWorkspace, IWorkspaceSession session,
        string sourceId, string relativePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session))
            return Task.FromResult(BookmarkRemoveStatus.WorkspaceMismatch);
        return RemoveFromSessionAsync(activeWorkspace, session, sourceId, relativePath, cancellationToken);
    }

    private static bool WorkspaceMatches(WorkspaceId activeWorkspace, IWorkspaceSession session) =>
        string.Equals(activeWorkspace.Value, session.Id, StringComparison.Ordinal);

    private static async Task<BookmarkListResult> ListFromSessionAsync(WorkspaceId workspace,
        IWorkspaceSession session, CancellationToken cancellationToken) =>
        new(BookmarkListStatus.Listed, await session.ListBookmarksAsync(workspace.Value, cancellationToken).ConfigureAwait(false));

    private static async Task<BookmarkRemoveStatus> RemoveFromSessionAsync(WorkspaceId workspace,
        IWorkspaceSession session, string sourceId, string relativePath, CancellationToken cancellationToken) =>
        await session.RemoveBookmarkAsync(workspace.Value, sourceId, relativePath, cancellationToken).ConfigureAwait(false)
            ? BookmarkRemoveStatus.Removed
            : BookmarkRemoveStatus.NotFound;
}

/// <summary>Outcome of a workspace-bound bookmark listing.</summary>
public enum BookmarkListStatus
{
    /// <summary>The list belongs to the selected workspace; it may contain no rows.</summary>
    Listed,
    /// <summary>The active session is bound to a different workspace.</summary>
    WorkspaceMismatch
}

/// <summary>Typed listing result; an empty list is distinct from a mismatched workspace.</summary>
public sealed record BookmarkListResult(BookmarkListStatus Status, IReadOnlyList<BookmarkReference> Bookmarks);

/// <summary>Outcome of removing a workspace-local bookmark.</summary>
public enum BookmarkRemoveStatus
{
    /// <summary>The matching reference was removed.</summary>
    Removed,
    /// <summary>No matching workspace/source/path reference was present.</summary>
    NotFound,
    /// <summary>The active session is bound to a different workspace.</summary>
    WorkspaceMismatch
}
