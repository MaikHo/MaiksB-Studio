namespace MaiksB.Studio.Localization;

/// <summary>German and English labels and safe status messages for the isolated learning-path panel.</summary>
public sealed record LearningPathsCopy(string Heading, string Refresh, string NewPath, string Rename,
    string NamePlaceholder, string Loading, string Empty, string Ready, string Created,
    string Renamed, string InvalidName, string WorkspaceMismatch, string Unavailable, string UnexpectedFailure)
{
    /// <summary>Returns display text for the selected interface language.</summary>
    public static LearningPathsCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Lernpfade", "Aktualisieren", "Lernpfad anlegen", "Umbenennen",
            "Name des Lernpfads", "Lernpfade werden geladen.",
            "Noch keine Lernpfade.", "Lernpfade bereit.", "Lernpfad angelegt.", "Lernpfad umbenannt.",
            "Der Name muss 1 bis 120 Zeichen enthalten.", "Der gebundene Arbeitsbereich stimmt nicht überein.",
            "Lernpfade sind derzeit nicht verfügbar.", "Unerwarteter Fehler bei den Lernpfaden."),
        UiLanguage.English => new("Learning paths", "Refresh", "Create path", "Rename",
            "Learning path name", "Loading learning paths.",
            "There are no learning paths yet.", "Learning paths are ready.", "Learning path created.",
            "Learning path renamed.", "The name must contain 1 to 120 characters.",
            "The bound workspace does not match.", "Learning paths are currently unavailable.",
            "Unexpected learning-path error."),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
