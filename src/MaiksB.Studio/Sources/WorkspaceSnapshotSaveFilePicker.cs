using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio.Sources;

/// <summary>Owns the result of one workspace snapshot save-file picker operation.</summary>
public sealed class WorkspaceSnapshotPickerOperation(Task<string?> selection) : FolderPickerOperation(selection);

/// <summary>Separates the native snapshot destination dialog from the workspace presentation.</summary>
public interface IWorkspaceSnapshotSaveFilePicker
{
    /// <summary>Returns one explicitly selected local destination, or null when the user cancels.</summary>
    WorkspaceSnapshotPickerOperation PickFileAsync(string title, CancellationToken cancellationToken);
}

/// <summary>Uses the owning window's native save picker without opening or replacing the selected file.</summary>
public sealed class AvaloniaWorkspaceSnapshotSaveFilePicker(Window owner) : IWorkspaceSnapshotSaveFilePicker
{
    /// <inheritdoc />
    public WorkspaceSnapshotPickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
        new(PickFileCoreAsync(title, cancellationToken));

    private async Task<string?> PickFileCoreAsync(string title, CancellationToken cancellationToken)
    {
        var selected = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = "workspace-backup.sqlite",
            FileTypeChoices = [new FilePickerFileType("SQLite backup") { Patterns = ["*.sqlite", "*.db"] }],
            ShowOverwritePrompt = false
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (selected is null) return null;
        if (!selected.Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local file.");
        return selected.Path.LocalPath;
    }
}
