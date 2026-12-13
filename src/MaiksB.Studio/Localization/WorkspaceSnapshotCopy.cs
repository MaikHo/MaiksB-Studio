namespace MaiksB.Studio.Localization;

/// <summary>Small, isolated bilingual copy for the workspace snapshot action.</summary>
internal sealed record WorkspaceSnapshotCopy(string Save, string PickerTitle, string Saved, string Cancelled,
    string DestinationExists, string DestinationNotAllowed, string Failed)
{
    internal static WorkspaceSnapshotCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Backup speichern", "Workspace-Backup speichern", "Backup wurde gespeichert.",
            "Backup abgebrochen.", "Die Zieldatei existiert bereits und blieb unverändert.",
            "Das Backup kann nicht innerhalb des verwalteten Workspace-Speichers gespeichert werden.",
            "Das Backup konnte nicht gespeichert werden."),
        UiLanguage.English => new("Save backup", "Save workspace backup", "Backup saved.", "Backup cancelled.",
            "The destination already exists and was left unchanged.",
            "A backup cannot be saved inside managed workspace storage.", "The backup could not be saved."),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
