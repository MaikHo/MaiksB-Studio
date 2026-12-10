using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Notes;

/// <summary>Workspace-bound capability for publishing one authoritative note as Markdown.</summary>
public interface IWorkspaceNoteMarkdownExportStore
{
    /// <summary>Identity of the workspace represented by this capability.</summary>
    string WorkspaceId { get; }

    /// <summary>Exports the current authoritative note to the caller-selected destination.</summary>
    Task<WorkspaceNoteMarkdownExportResult> ExportAsync(string workspaceId, string noteId, string destinationPath,
        CancellationToken cancellationToken);
}

/// <summary>Safe result of an explicit note export request.</summary>
public enum WorkspaceNoteMarkdownExportStatus
{
    /// <summary>The complete note was published.</summary>
    Exported,
    /// <summary>The selected workspace does not match the capability.</summary>
    WorkspaceMismatch,
    /// <summary>The note ID is invalid or the note no longer exists.</summary>
    NoteNotFound,
    /// <summary>The destination exists and was left unchanged.</summary>
    DestinationExists,
    /// <summary>The destination is in managed workspace data or a known source root.</summary>
    DestinationNotAllowed,
    /// <summary>Cancellation was observed before publication.</summary>
    Cancelled,
    /// <summary>A known local path or file operation failed safely.</summary>
    Failed
}

/// <summary>Export outcome without content, paths, or raw adapter errors.</summary>
public sealed record WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus Status);

/// <summary>Coordinates a Markdown export using the capability bound to the explicitly selected workspace.</summary>
public sealed class ExportWorkspaceNoteMarkdown
{
    /// <summary>Exports the authoritative note by ID to the explicitly supplied destination.</summary>
    public Task<WorkspaceNoteMarkdownExportResult> ExecuteAsync(WorkspaceId selectedWorkspace,
        IWorkspaceNoteMarkdownExportStore exportStore, string noteId, string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exportStore);
        if (!string.Equals(selectedWorkspace.Value, exportStore.WorkspaceId, StringComparison.Ordinal))
            return Task.FromResult(new WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus.WorkspaceMismatch));
        if (!Guid.TryParseExact(noteId, "N", out var parsed) ||
            !string.Equals(parsed.ToString("N"), noteId, StringComparison.Ordinal))
            return Task.FromResult(new WorkspaceNoteMarkdownExportResult(WorkspaceNoteMarkdownExportStatus.NoteNotFound));
        return exportStore.ExportAsync(selectedWorkspace.Value, noteId, destinationPath, cancellationToken);
    }
}
