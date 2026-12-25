namespace MaiksB.Studio.Localization;

/// <summary>Localized manual repetition controls and outcomes.</summary>
public sealed record LearningAttemptsCopy(string Heading, string Refresh, string Correct, string Incorrect,
    string Unanswered, string NextReview, string ReviewLabel, string NoSelection, string Unavailable, string InvalidDate,
    string Empty, string Ready, string Saved, string SavedReloadFailed, string Limit, string Failed, string Cancelled)
{
    /// <summary>Returns the labels and messages for the selected language.</summary>
    public static LearningAttemptsCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Übungsversuche und Wiederholungen", "Versuche laden", "Richtig", "Falsch", "Unbeantwortet",
            "Nächste Wiederholung (optional, UTC: yyyy-MM-dd HH:mm)", "Wiederholung", "Bitte eine gespeicherte Übung auswählen.",
            "Übungsversuche sind nicht verfügbar.", "Bitte eine gültige zukünftige UTC-Zeit im angegebenen Format eingeben.",
            "Noch keine Versuche.", "Versuche geladen.", "Versuch gespeichert.", "Versuch gespeichert, Liste konnte nicht geladen werden.",
            "Das Limit von 200 Versuchen ist erreicht.", "Übungsversuche konnten nicht verarbeitet werden.", "Vorgang abgebrochen.")
        : new("Exercise attempts and reviews", "Load attempts", "Correct", "Incorrect", "Unanswered",
            "Next review (optional, UTC: yyyy-MM-dd HH:mm)", "Next review", "Select a saved exercise.",
            "Exercise attempts are unavailable.", "Enter a valid future UTC time in the specified format.",
            "No attempts yet.", "Attempts loaded.", "Attempt saved.", "Attempt saved, but the list could not be loaded.",
            "The limit of 200 attempts has been reached.", "Exercise attempts could not be processed.", "Operation cancelled.");
}
