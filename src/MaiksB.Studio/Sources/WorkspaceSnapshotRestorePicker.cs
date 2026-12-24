using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio.Sources;

/// <summary>Provides explicit snapshot-file and destination-parent selections for a restore command.</summary>
public interface IWorkspaceSnapshotRestorePicker
{
    /// <summary>Returns one selected local SQLite snapshot, or null when dismissed.</summary>
    FolderPickerOperation PickSnapshotFileAsync(string title, CancellationToken cancellationToken);

    /// <summary>Returns one selected local parent folder, or null when dismissed.</summary>
    FolderPickerOperation PickTargetParentFolderAsync(string title, CancellationToken cancellationToken);
}

/// <summary>Uses the owning window's native open-file and folder pickers for one restore request.</summary>
public sealed class AvaloniaWorkspaceSnapshotRestorePicker(Window owner) : IWorkspaceSnapshotRestorePicker
{
    /// <inheritdoc />
    public FolderPickerOperation PickSnapshotFileAsync(string title, CancellationToken cancellationToken) =>
        new(PickSnapshotCoreAsync(title, cancellationToken));

    /// <inheritdoc />
    public FolderPickerOperation PickTargetParentFolderAsync(string title, CancellationToken cancellationToken) =>
        new(PickParentCoreAsync(title, cancellationToken));

    private async Task<string?> PickSnapshotCoreAsync(string title, CancellationToken cancellationToken)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("SQLite workspace snapshot") { Patterns = ["*.sqlite", "*.db"] }]
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (files.Count == 0) return null;
        if (files.Count != 1 || !files[0].Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local snapshot file.");
        return files[0].Path.LocalPath;
    }

    private async Task<string?> PickParentCoreAsync(string title, CancellationToken cancellationToken)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = title
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (folders.Count == 0) return null;
        if (folders.Count != 1 || !folders[0].Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local parent folder.");
        return folders[0].Path.LocalPath;
    }
}
