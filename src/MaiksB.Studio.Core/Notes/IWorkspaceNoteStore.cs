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

    /// <summary>Updates note text without changing its ID or creation instant.</summary>
    Task<bool> UpdateNoteAsync(WorkspaceNote note, CancellationToken cancellationToken = default);

    /// <summary>Deletes one note by its independent ID.</summary>
    Task<bool> DeleteNoteAsync(string noteId, CancellationToken cancellationToken = default);
}
