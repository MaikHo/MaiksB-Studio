using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio.Sources;

/// <summary>Separates the native folder dialog from scanning for UI testing.</summary>
public interface IMarkdownFolderPicker
{
    /// <summary>Returns a selected local folder, or null if the user dismissed the dialog.</summary>
    FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken);
}

/// <summary>Path-lifetime wrapper consumed by the shared window picker slot.</summary>
public class FolderPickerOperation(Task<string?> selection) : NativePathPickerOperation(selection);

/// <summary>Avalonia adapter for one explicit local folder selection.</summary>
public sealed class AvaloniaMarkdownFolderPicker(Window owner) : IMarkdownFolderPicker
{
    /// <inheritdoc />
    public FolderPickerOperation PickFolderAsync(string title, CancellationToken cancellationToken) =>
        new(PickFolderCoreAsync(title, cancellationToken));

    private async Task<string?> PickFolderCoreAsync(string title, CancellationToken cancellationToken)
    {
        // Avalonia's native picker API has no cancellation token. Keep this operation active until the native
        // dialog itself closes, then honor cancellation before handing the selection to the scanner.
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = title
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (folders.Count == 0) return null;
        if (folders.Count != 1 || !folders[0].Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local folder.");
        return folders[0].Path.LocalPath;
    }
}
