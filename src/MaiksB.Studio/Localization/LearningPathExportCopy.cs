namespace MaiksB.Studio.Localization;

/// <summary>Localized labels and typed outcomes for explicit saved learning-path export.</summary>
public sealed record LearningPathExportCopy(string Export, string PickerTitle, string SavedOnly, string Exported,
    string Cancelled, string Conflict, string Exists, string Forbidden, string Failed)
{
    /// <summary>Returns the current language labels.</summary>
    public static LearningPathExportCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Lernpfad als JSON exportieren", "Lernpfad als JSON speichern",
            "Exportiert nur den gespeicherten Stand des ausgewählten Lernpfads, keine ungespeicherten Entwürfe.",
            "Lernpfad exportiert.", "Export abgebrochen.", "Der gespeicherte Lernpfad hat sich geändert. Bitte erneut exportieren.",
            "Die Datei existiert bereits und wurde nicht überschrieben.", "Das gewählte Ziel ist nicht zulässig.",
            "Der Lernpfad konnte nicht vollständig exportiert werden.")
        : new("Export learning path as JSON", "Save learning path as JSON",
            "Exports only the saved selected learning path, not unsaved drafts.",
            "Learning path exported.", "Export cancelled.", "The saved learning path changed. Please export again.",
            "The file already exists and was not overwritten.", "The selected destination is not allowed.",
            "The complete learning path could not be exported.");
}
