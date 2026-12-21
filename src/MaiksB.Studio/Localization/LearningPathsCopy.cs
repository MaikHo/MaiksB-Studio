namespace MaiksB.Studio.Localization;

/// <summary>German and English labels and safe status messages for the isolated learning-path panel.</summary>
public sealed record LearningPathsCopy(string Heading, string Refresh, string NewPath, string Rename,
    string NamePlaceholder, string Loading, string Empty, string Ready, string Created,
    string Renamed, string InvalidName, string WorkspaceMismatch, string Unavailable, string UnexpectedFailure,
    string LessonsHeading, string RefreshLessons, string LessonTitlePlaceholder, string LessonTextPlaceholder,
    string CreateLesson, string LessonsUnavailable, string LessonsInactive, string LessonsLoading,
    string LessonsEmpty, string LessonsReady, string LessonCreated, string InvalidLesson,
    string LessonPathMissing, string LessonUnexpectedFailure, string LessonContentEmpty,
    string RenameLesson, string SelectedLessonTitlePlaceholder, string LessonRenamed, string InvalidLessonTitle, string LessonRenameMissing,
    string SelectedLessonTextLabel, string SaveLessonText, string LessonTextSaved, string InvalidLessonText,
    string LessonTextSaveMissing, string LessonTextSaveFailure,
    string MarkLessonCompleted, string MarkLessonOpen, string LessonOpenStatus, string LessonCompletedStatus,
    string LessonCompletionSaved, string LessonCompletionMissing, string LessonCompletionFailure)
{
    /// <summary>Returns display text for the selected interface language.</summary>
    public static LearningPathsCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Lernpfade", "Aktualisieren", "Lernpfad anlegen", "Umbenennen",
            "Name des Lernpfads", "Lernpfade werden geladen.",
            "Noch keine Lernpfade.", "Lernpfade bereit.", "Lernpfad angelegt.", "Lernpfad umbenannt.",
            "Der Name muss 1 bis 120 Zeichen enthalten.", "Der gebundene Arbeitsbereich stimmt nicht überein.",
            "Lernpfade sind derzeit nicht verfügbar.", "Unerwarteter Fehler bei den Lernpfaden.",
            "Lektionen", "Lektionen aktualisieren", "Titel der Lektion", "Optionaler Lektionstext", "Lektion anlegen",
            "Lektionen sind für diesen Aufrufer nicht verfügbar.", "Wähle einen Lernpfad aus.", "Lektionen werden geladen.",
            "Noch keine Lektionen in diesem Lernpfad.", "Lektionen bereit.", "Lektion angelegt.",
            "Gib einen Titel mit 1 bis 120 Zeichen und höchstens 4000 Zeichen Text ein.",
            "Der ausgewählte Lernpfad ist nicht mehr vorhanden.", "Unerwarteter Fehler bei den Lektionen.", "Kein zusätzlicher Text.",
            "Lektion umbenennen", "Titel der ausgewählten Lektion", "Lektion umbenannt.", "Der Titel muss 1 bis 120 Zeichen enthalten.", "Die ausgewählte Lektion ist nicht mehr vorhanden.",
            "Text der ausgewählten Lektion", "Text speichern", "Lektionstext gespeichert.", "Der Text darf höchstens 4000 Zeichen enthalten.",
            "Der Text der ausgewählten Lektion konnte nicht gespeichert werden.", "Unerwarteter Fehler beim Speichern des Lektionstexts.",
            "Als abgeschlossen markieren", "Wieder als offen markieren", "Status: Offen", "Status: Abgeschlossen",
            "Abschlussstatus gespeichert.", "Der Status der ausgewählten Lektion konnte nicht gespeichert werden.",
            "Unerwarteter Fehler beim Speichern des Abschlussstatus."),
        UiLanguage.English => new("Learning paths", "Refresh", "Create path", "Rename",
            "Learning path name", "Loading learning paths.",
            "There are no learning paths yet.", "Learning paths are ready.", "Learning path created.",
            "Learning path renamed.", "The name must contain 1 to 120 characters.",
            "The bound workspace does not match.", "Learning paths are currently unavailable.",
            "Unexpected learning-path error.",
            "Lessons", "Refresh lessons", "Lesson title", "Optional lesson text", "Create lesson",
            "Lessons are not available to this caller.", "Select a learning path.", "Loading lessons.",
            "There are no lessons in this learning path yet.", "Lessons are ready.", "Lesson created.",
            "Enter a title with 1 to 120 characters and at most 4000 text characters.",
            "The selected learning path no longer exists.", "Unexpected lesson error.", "No additional text.",
            "Rename lesson", "Selected lesson title", "Lesson renamed.", "The title must contain 1 to 120 characters.", "The selected lesson no longer exists.",
            "Text for the selected lesson", "Save text", "Lesson text saved.", "Text must contain at most 4000 characters.",
            "The selected lesson text could not be saved.", "Unexpected error while saving lesson text.",
            "Mark as completed", "Mark as open", "Status: Open", "Status: Completed",
            "Completion status saved.", "The selected lesson status could not be saved.",
            "Unexpected error while saving lesson status."),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
