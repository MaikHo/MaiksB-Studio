namespace MaiksB.Studio.Localization;

/// <summary>Localized copy for restoring one selected snapshot into a new workspace root.</summary>
internal sealed record WorkspaceSnapshotRestoreCopy(string BackupRestore, string Restore, string TargetName, string TargetNameHint,
    string SnapshotPickerTitle, string ParentPickerTitle, string Restored, string Cancelled, string Rejected,
    string TargetExists, string Failed)
{
    internal static WorkspaceSnapshotRestoreCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Backup und Wiederherstellung", "Backup wiederherstellen", "Name des neuen Workspace-Ordners",
            "Der Ordner wird unter einem ausgewählten Elternordner neu angelegt. Der Workspace wird nicht geöffnet.",
            "Workspace-Backup auswählen", "Elternordner für den neuen Workspace auswählen",
            "Backup wiederhergestellt. Öffne den neuen Workspace anschließend ausdrücklich.",
            "Wiederherstellung abgebrochen.", "Das Backup ist ungültig oder nicht kompatibel.",
            "Der Zielordner existiert bereits und blieb unverändert.",
            "Das Backup konnte nicht wiederhergestellt werden."),
        UiLanguage.English => new("Backup and restore", "Restore backup", "Name for the new workspace folder",
            "The folder will be created under a selected parent folder. The workspace will not be opened.",
            "Select workspace backup", "Select parent folder for the new workspace",
            "Backup restored. Open the new workspace explicitly when ready.", "Restore cancelled.",
            "The backup is invalid or incompatible.", "The destination folder already exists and was left unchanged.",
            "The backup could not be restored."),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
