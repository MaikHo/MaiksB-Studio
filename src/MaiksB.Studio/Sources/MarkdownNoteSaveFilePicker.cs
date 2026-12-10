using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MaiksB.Studio.Sources;

/// <summary>Owns the result of one Markdown save-file-picker operation.</summary>
public sealed class MarkdownNoteFilePickerOperation(Task<string?> selection) : FolderPickerOperation(selection);

/// <summary>Separates the native Markdown destination dialog from the notes presentation for UI testing.</summary>
public interface IMarkdownNoteSaveFilePicker
{
    /// <summary>Returns the explicitly selected local destination, or null when the user cancels.</summary>
    MarkdownNoteFilePickerOperation PickFileAsync(string title, CancellationToken cancellationToken);
}

/// <summary>Uses the owning window's native save picker without opening or writing the selected file.</summary>
public sealed class AvaloniaMarkdownNoteSaveFilePicker(Window owner) : IMarkdownNoteSaveFilePicker
{
    /// <inheritdoc />
    public MarkdownNoteFilePickerOperation PickFileAsync(string title, CancellationToken cancellationToken) =>
        new(PickFileCoreAsync(title, cancellationToken));

    private async Task<string?> PickFileCoreAsync(string title, CancellationToken cancellationToken)
    {
        var selected = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md", "*.markdown"] }],
            ShowOverwritePrompt = false
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (selected is null) return null;
        if (!selected.Path.IsFile)
            throw new InvalidOperationException("The picker did not return one local file.");
        return selected.Path.LocalPath;
    }
}
