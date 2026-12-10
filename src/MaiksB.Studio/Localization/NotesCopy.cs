namespace MaiksB.Studio.Localization;

/// <summary>German and English labels and safe status messages for the isolated notes presentation.</summary>
public sealed record NotesCopy(string Heading, string Refresh, string NewNote, string Save, string Remove,
    string EditorPlaceholder, string NoWorkspace, string Empty, string Ready, string Draft, string Created,
    string Updated, string RemovedStatus, string Conflict, string InputRejected, string WorkspaceMismatch,
    string Unavailable, string UnexpectedFailure)
{
    /// <summary>Returns display text for the selected interface language.</summary>
    public static NotesCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Notizen", "Aktualisieren", "Neue Notiz", "Speichern", "Entfernen",
            "Notiztext in Markdown", "Kein Arbeitsbereich geöffnet.", "Noch keine Notizen.", "Notizen bereit.",
            "Neue Notiz wird bearbeitet.", "Notiz erstellt.", "Notiz geändert.", "Notiz entfernt.",
            "Die Notiz wurde zwischenzeitlich geändert oder entfernt. Bitte aktualisieren, bevor Sie erneut speichern.",
            "Der Notiztext ist ungültig oder zu lang.", "Der Arbeitsbereich stimmt nicht mehr mit der Notiz überein.",
            "Die Notizen sind derzeit nicht verfügbar.", "Unerwarteter Fehler bei den Notizen."),
        UiLanguage.English => new("Notes", "Refresh", "New note", "Save", "Remove", "Note text in Markdown",
            "No workspace is open.", "There are no notes yet.", "Notes are ready.", "Editing a new note.",
            "Note created.", "Note updated.", "Note removed.",
            "This note changed or was removed meanwhile. Refresh before saving again.",
            "The note text is invalid or too long.", "The workspace no longer matches this note.",
            "Notes are currently unavailable.", "Unexpected notes error."),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
