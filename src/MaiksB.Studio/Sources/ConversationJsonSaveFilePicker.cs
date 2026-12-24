using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio.Sources;

/// <summary>Separates the native destination dialog from conversation presentation.</summary>
public interface IConversationJsonSaveFilePicker
{
    /// <summary>Returns the selected local destination, or null when dismissed.</summary>
    FolderPickerOperation PickFileAsync(string title, CancellationToken cancellationToken);
}

/// <summary>Uses the owning window's native save picker without writing the selected file.</summary>
public sealed class AvaloniaConversationJsonSaveFilePicker(Window owner) : IConversationJsonSaveFilePicker
{
    /// <inheritdoc />
    public FolderPickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
        new(PickFileCoreAsync(title, cancellationToken));

    private async Task<string?> PickFileCoreAsync(string title, CancellationToken cancellationToken)
    {
        var selected = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
            ShowOverwritePrompt = false
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (selected is null) return null;
        if (!selected.Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local file.");
        return selected.Path.LocalPath;
    }
}
