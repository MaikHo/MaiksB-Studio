namespace MaiksB.Studio.Localization;

/// <summary>Localized labels for manual citations, not source permissions.</summary>
public sealed record LearningSourceReferencesCopy(string Heading, string LoadPath, string LoadLesson, string LoadExercise,
    string LoadFlashcard, string Instructions, string Save, string NoSelection, string Unavailable,
    string Ready, string Saved, string Invalid, string Conflict, string Failed, string Cancelled)
{
    /// <summary>Returns the current language labels.</summary>
    public static LearningSourceReferencesCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Quellenreferenzen", "Lernpfad laden", "Lektion laden", "Übung laden", "Karteikarte laden",
            "Eine manuelle Quellenangabe pro Zeile (z. B. Titel, URL, Seite). Links werden nicht geöffnet oder freigegeben.",
            "Quellenreferenzen speichern", "Bitte zuerst die Quellenreferenzen eines ausgewählten Elements laden.",
            "Quellenreferenzen sind nicht verfügbar.", "Quellenreferenzen geladen.", "Quellenreferenzen gespeichert.",
            "Maximal 20 nicht leere Angaben, je 1.024 Zeichen, insgesamt 8.192 Zeichen. Keine Steuerzeichen.",
            "Die Quellenreferenzen wurden zwischenzeitlich geändert. Bitte neu laden.",
            "Quellenreferenzen konnten nicht verarbeitet werden.", "Vorgang abgebrochen.")
        : new("Source references", "Load learning path", "Load lesson", "Load exercise", "Load flashcard",
            "One manual citation per line (e.g. title, URL, page). Links are not opened or authorized.",
            "Save source references", "First load the references of a selected item.",
            "Source references are unavailable.", "Source references loaded.", "Source references saved.",
            "At most 20 nonempty entries, up to 1,024 characters each and 8,192 in total. No control characters.",
            "The source references changed. Reload them first.",
            "Source references could not be processed.", "Operation cancelled.");
}
