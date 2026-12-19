namespace MaiksB.Studio.Localization;

/// <summary>German and English labels and safe status messages for the isolated notes presentation.</summary>
public sealed record NotesCopy(string Heading, string Refresh, string NewNote, string Save, string Remove, string Discard,
    string EditorPlaceholder, string NoWorkspace, string Empty, string Ready, string Draft, string Created,
    string Updated, string RemovedStatus, string Conflict, string UnsavedChanges, string InputRejected, string WorkspaceMismatch,
    string Unavailable, string UnexpectedFailure, string ListNotLoaded, string ListLoading, string ListCurrent,
    string ListUnavailable, string ListCancelled, string WorkspaceSwitchBlocked, string Export,
    string ExportPickerTitle, string Exported, string ExportDestinationExists, string ExportDestinationNotAllowed,
    string ExportCancelled, string ExportFailed, string SetSourceReference, string OpenSourceReference)
{
    /// <summary>Returns display text for the selected interface language.</summary>
    public static NotesCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Notizen", "Aktualisieren", "Neue Notiz", "Speichern", "Entfernen", "Änderungen verwerfen",
            "Notiztext in Markdown", "Kein Arbeitsbereich geöffnet.", "Noch keine Notizen.", "Notizen bereit.",
            "Neue Notiz wird bearbeitet.", "Notiz erstellt.", "Notiz geändert.", "Notiz entfernt.",
            "Die Notiz wurde zwischenzeitlich geändert oder entfernt. Verwerfen Sie die lokale Änderung und aktualisieren Sie vor erneutem Speichern.",
            "Ungespeicherte Änderungen. Bitte speichern oder ausdrücklich verwerfen.",
            "Der Notiztext ist ungültig oder zu lang.", "Der Arbeitsbereich stimmt nicht mehr mit der Notiz überein.",
            "Die Notizen sind derzeit nicht verfügbar.", "Unerwarteter Fehler bei den Notizen.",
            "Notizenliste noch nicht geladen.", "Notizenliste wird aktualisiert.", "Notizenliste ist aktuell.",
            "Listenaktualisierung fehlgeschlagen.", "Listenaktualisierung abgebrochen.",
            "Speichern Sie die Notiz oder verwenden Sie ausdrücklich „Änderungen verwerfen“, bevor Sie den Arbeitsbereich wechseln.",
            "Markdown exportieren", "Markdown-Datei auswählen", "Notiz exportiert.",
            "Die Zieldatei existiert bereits und blieb unverändert.",
            "Das Ziel liegt in verwalteten Daten oder einer bekannten Quelle.", "Export abgebrochen.",
            "Notiz konnte nicht exportiert werden.", "Fundstelle erfassen/entfernen", "Fundstelle öffnen"),
        UiLanguage.English => new("Notes", "Refresh", "New note", "Save", "Remove", "Discard changes", "Note text in Markdown",
            "No workspace is open.", "There are no notes yet.", "Notes are ready.", "Editing a new note.",
            "Note created.", "Note updated.", "Note removed.",
            "This note changed or was removed meanwhile. Discard the local edit, then refresh before saving again.",
            "Unsaved changes. Save or explicitly discard them.",
            "The note text is invalid or too long.", "The workspace no longer matches this note.",
            "Notes are currently unavailable.", "Unexpected notes error.", "Notes list has not been loaded.",
            "Refreshing notes list.", "Notes list is current.", "Notes list refresh failed.",
            "Notes list refresh was cancelled.",
            "Save the note or explicitly use “Discard changes” before switching workspaces.",
            "Export Markdown", "Choose a Markdown file", "Note exported.",
            "The destination already exists and was left unchanged.",
            "The destination is in managed data or a known source.", "Export cancelled.",
            "The note could not be exported.", "Capture/remove source reference", "Open source reference"),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
