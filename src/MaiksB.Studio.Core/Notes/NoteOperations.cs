using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Bookmarks;

namespace MaiksB.Studio.Core.Notes;

/// <summary>Runs UI-independent create, read, update, and delete operations for one active workspace.</summary>
public sealed class NoteOperations
{
    /// <summary>Creates a note with a new independent ID in the explicitly active workspace.</summary>
    public async Task<NoteCreateResult> CreateAsync(WorkspaceId activeWorkspace, IWorkspaceNoteStore session,
        string content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session))
            return new NoteCreateResult(NoteOperationStatus.WorkspaceMismatch, null);

        var note = WorkspaceNote.Create(content);
        await session.CreateNoteAsync(note, cancellationToken).ConfigureAwait(false);
        return new NoteCreateResult(NoteOperationStatus.Completed, note);
    }

    /// <summary>Lists notes from the explicitly active workspace, including an empty successful list.</summary>
    public async Task<NoteListResult> ListAsync(WorkspaceId activeWorkspace, IWorkspaceNoteStore session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session))
            return new NoteListResult(NoteOperationStatus.WorkspaceMismatch, Array.Empty<WorkspaceNote>());
        return new NoteListResult(NoteOperationStatus.Completed,
            await session.ListNotesAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Reads one note by its independent ID from the explicitly active workspace.</summary>
    public async Task<NoteReadResult> GetAsync(WorkspaceId activeWorkspace, IWorkspaceNoteStore session,
        string noteId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session))
            return new NoteReadResult(NoteOperationStatus.WorkspaceMismatch, null);
        if (!IsNoteId(noteId)) return new NoteReadResult(NoteOperationStatus.NotFound, null);
        var note = await session.GetNoteAsync(noteId, cancellationToken).ConfigureAwait(false);
        return new NoteReadResult(note is null ? NoteOperationStatus.NotFound : NoteOperationStatus.Completed, note);
    }

    /// <summary>Replaces note text only if the active note still has the revision carried by the supplied snapshot.</summary>
    public async Task<NoteOperationStatus> UpdateAsync(WorkspaceId activeWorkspace, IWorkspaceNoteStore session,
        WorkspaceNote snapshot, string content, CancellationToken cancellationToken = default)
    {
        return (await UpdateWithResultAsync(activeWorkspace, session, snapshot, content, cancellationToken)
            .ConfigureAwait(false)).Status;
    }

    /// <summary>Updates a note and returns the exact replacement snapshot committed by this operation.</summary>
    public async Task<NoteUpdateResult> UpdateWithResultAsync(WorkspaceId activeWorkspace, IWorkspaceNoteStore session,
        WorkspaceNote snapshot, string content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session)) return new NoteUpdateResult(NoteOperationStatus.WorkspaceMismatch, null);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsNoteId(snapshot.Id)) return new NoteUpdateResult(NoteOperationStatus.NotFound, null);
        var replacement = snapshot.WithContent(content);
        var updated = await session.UpdateNoteAsync(replacement, snapshot, cancellationToken).ConfigureAwait(false);
        return updated
            ? new NoteUpdateResult(NoteOperationStatus.Completed, replacement)
            : new NoteUpdateResult(NoteOperationStatus.Conflict, null);
    }

    /// <summary>Sets or clears an explicitly supplied source reference with the note revision CAS.</summary>
    public async Task<NoteUpdateResult> SetSourceReferenceAsync(WorkspaceId activeWorkspace,
        IWorkspaceNoteStore session, WorkspaceNote snapshot, BookmarkReference? reference,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!WorkspaceMatches(activeWorkspace, session) ||
            (reference is not null && reference.WorkspaceId != activeWorkspace))
            return new NoteUpdateResult(NoteOperationStatus.WorkspaceMismatch, null);
        if (!IsNoteId(snapshot.Id)) return new NoteUpdateResult(NoteOperationStatus.NotFound, null);
        var replacement = snapshot.WithSourceReference(reference);
        var updated = await session.UpdateNoteAsync(replacement, snapshot, cancellationToken).ConfigureAwait(false);
        return updated ? new NoteUpdateResult(NoteOperationStatus.Completed, replacement)
            : new NoteUpdateResult(NoteOperationStatus.Conflict, null);
    }

    /// <summary>Deletes one note only if its revision still matches the supplied workspace snapshot.</summary>
    public async Task<NoteOperationStatus> DeleteAsync(WorkspaceId activeWorkspace, IWorkspaceNoteStore session,
        WorkspaceNote snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!WorkspaceMatches(activeWorkspace, session)) return NoteOperationStatus.WorkspaceMismatch;
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsNoteId(snapshot.Id)) return NoteOperationStatus.NotFound;
        return await session.DeleteNoteAsync(snapshot, cancellationToken).ConfigureAwait(false)
            ? NoteOperationStatus.Completed
            : NoteOperationStatus.Conflict;
    }

    private static bool WorkspaceMatches(WorkspaceId activeWorkspace, IWorkspaceNoteStore session) =>
        string.Equals(activeWorkspace.Value, session.WorkspaceId, StringComparison.Ordinal);

    private static bool IsNoteId(string? noteId) =>
        Guid.TryParseExact(noteId, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), noteId, StringComparison.Ordinal);
}

/// <summary>Result of creating one note.</summary>
public sealed record NoteCreateResult(NoteOperationStatus Status, WorkspaceNote? Note);

/// <summary>Result of reading one note.</summary>
public sealed record NoteReadResult(NoteOperationStatus Status, WorkspaceNote? Note);

/// <summary>Result of updating a note, carrying the exact revision snapshot supplied to the committed write.</summary>
public sealed record NoteUpdateResult(NoteOperationStatus Status, WorkspaceNote? Note);

/// <summary>Result of listing workspace-local notes.</summary>
public sealed record NoteListResult(NoteOperationStatus Status, IReadOnlyList<WorkspaceNote> Notes);

/// <summary>Status shared by workspace-bound note operations.</summary>
public enum NoteOperationStatus
{
    /// <summary>The operation completed successfully.</summary>
    Completed,
    /// <summary>The active workspace does not match the bound workspace session.</summary>
    WorkspaceMismatch,
    /// <summary>The requested note ID is invalid, or a read found no matching note.</summary>
    NotFound,
    /// <summary>The note is absent or its revision changed after the supplied snapshot was read.</summary>
    Conflict
}
