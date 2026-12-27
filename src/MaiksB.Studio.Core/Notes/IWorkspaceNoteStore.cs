using MaiksB.Studio.Core.Bookmarks;

namespace MaiksB.Studio.Core.Notes;

/// <summary>Workspace-bound capability for authoritative notes, independent from source and index roles.</summary>
public interface IWorkspaceNoteStore
{
    /// <summary>Opaque identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Creates one independently identified note.</summary>
    Task CreateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default);

    /// <summary>Reads one note by its independent ID.</summary>
    Task<WorkspaceNote?> GetNoteAsync(string noteId, CancellationToken cancellationToken = default);

    /// <summary>Lists all notes for this workspace.</summary>
    Task<IReadOnlyList<WorkspaceNote>> ListNotesAsync(CancellationToken cancellationToken = default);

    /// <summary>Maximum notes inspected in one source-reference snapshot.</summary>
    const int ReferenceScanLimit = 128;

    /// <summary>Reads only stored source bindings, one per linked note. Null means unavailable or
    /// more than ReferenceScanLimit notes. Cancellation aborts the read.</summary>
    Task<IReadOnlyList<BookmarkReference>?> ReadNoteReferencesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BookmarkReference>?>(null);

    /// <summary>Updates a note only when its persisted revision matches the snapshot's predecessor revision.</summary>
    /// <param name="note">Replacement snapshot with the next revision.</param>
    /// <param name="expectedSnapshot">Snapshot whose note identity and revision must still match in storage.</param>
    /// <param name="cancellationToken">Cancels the workspace write before commit.</param>
    /// <returns>False when the note is missing or the precondition no longer matches.</returns>
    Task<bool> UpdateNoteAsync(WorkspaceNote note, WorkspaceNote expectedSnapshot,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a note only when its persisted revision matches the caller's snapshot.</summary>
    /// <param name="snapshot">Snapshot carrying the note identity and expected revision.</param>
    /// <param name="cancellationToken">Cancels the workspace write before commit.</param>
    /// <returns>False when the note is missing or the precondition no longer matches.</returns>
    Task<bool> DeleteNoteAsync(WorkspaceNote snapshot,
        CancellationToken cancellationToken = default);
}
