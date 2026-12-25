using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Outcome of publishing the selected learning path, without returning file paths or adapter errors.</summary>
public enum LearningPathFileExportStatus
{
    /// <summary>The complete file was published.</summary>
    Exported,
    /// <summary>The active workspace or selected identity does not match the capability.</summary>
    SelectionMismatch,
    /// <summary>The selected path no longer exists.</summary>
    NotFound,
    /// <summary>The authoritative snapshot has changed since preparation.</summary>
    Conflict,
    /// <summary>The existing destination was left untouched.</summary>
    DestinationExists,
    /// <summary>The destination is a managed location, known source, or unsupported network path.</summary>
    DestinationNotAllowed,
    /// <summary>Cancellation was observed before publication.</summary>
    Cancelled,
    /// <summary>The snapshot or destination cannot be safely exported.</summary>
    Failed
}

/// <summary>Separate workspace-bound capability for explicit local publication.</summary>
public interface IWorkspaceLearningPathFileExportStore : IWorkspaceLearningPathExportStore
{
    /// <summary>Revalidates the complete prepared payload before publishing it without replacement.</summary>
    Task<LearningPathFileExportStatus> ExportFileAsync(string selectedPathId, string expectedJson,
        string destinationPath, CancellationToken cancellationToken = default);
}

/// <summary>Checks the operation against the caller's selected workspace and prepared payload.</summary>
public static class WorkspaceLearningPathFileExport
{
    /// <summary>Delegates to the workspace-bound publication adapter after checking the selection.</summary>
    public static Task<LearningPathFileExportStatus> ExecuteAsync(WorkspaceId workspace,
        IWorkspaceLearningPathFileExportStore store, string selectedPathId, LearningPathExportPayload prepared,
        string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(prepared);
        if (!WorkspaceId.TryParse(workspace.Value, out _) || workspace.Value != store.WorkspaceId ||
            !WorkspaceId.TryParse(selectedPathId, out _))
            return Task.FromResult(LearningPathFileExportStatus.SelectionMismatch);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(LearningPathFileExportStatus.Cancelled);
        if (prepared.Status != LearningPathExportStatus.Ready || string.IsNullOrEmpty(prepared.Json) ||
            prepared.Json.Length > WorkspaceLearningPathExport.MaximumBytes)
            return Task.FromResult(LearningPathFileExportStatus.Failed);
        return store.ExportFileAsync(selectedPathId, prepared.Json, destinationPath, cancellationToken);
    }
}
