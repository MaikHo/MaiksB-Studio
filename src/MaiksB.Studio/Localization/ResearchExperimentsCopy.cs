namespace MaiksB.Studio.Localization;

/// <summary>Localized text for the research experiment panel.</summary>
public sealed record ResearchExperimentsCopy(string Heading, string Refresh, string Loading, string Empty,
    string Ready, string Unavailable, string UnexpectedFailure, string SelectPrompt, string Kind,
    string Question, string Setup, string SoftwareVersion, string DataVersion, string Measures,
    string Sources, string ReproductionSteps, string Example, string Simulation, string Measurement,
    string CreateHeading, string SelectKind, string Create, string Created, string InvalidInput,
    string MeasureName, string MeasureValue, string MeasureUnit, string OnePerLine, string UseCurrentDraft,
    string CreateFailure, string OutcomeUnknown, string OutcomeUnknownRefreshed,
    string ExportFormat, string Markdown, string Json, string Csv, string PrepareExport, string CopyExport,
    string ExportReady, string ExportUnavailable, string ClipboardUnavailable, string ClipboardCopied,
    string ClipboardFailed, string EditQuestion, string SaveQuestion, string QuestionSaved, string QuestionFailure,
    string EditSetup, string SaveSetup, string SetupSaved, string SetupFailure,
    string EditVersions, string SaveVersions, string VersionsSaved, string VersionsFailure)
{
    /// <summary>Returns panel labels in the selected language.</summary>
    public static ResearchExperimentsCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Forschungsexperimente", "Aktualisieren", "Experimente werden geladen.",
            "In diesem Arbeitsbereich sind noch keine Experimente gespeichert.", "Experimente bereit.",
            "Experimente sind derzeit nicht verfügbar.", "Unerwarteter Fehler beim Laden der Experimente.",
            "Wählen Sie ein Experiment aus, um die Details anzuzeigen.", "Art", "Fragestellung", "Aufbau",
            "Softwareversion", "Datenversion", "Messgrößen", "Quellen", "Reproduktionsschritte",
            "Beispiel", "Simulation", "Messung", "Experiment anlegen", "Art auswählen", "Anlegen",
            "Experiment wurde gespeichert.", "Bitte alle Pflichtfelder ausfüllen; Schritte und Quellen jeweils eine Zeile pro Eintrag.",
            "Messgröße", "Wert", "Einheit (optional)", "Je Eintrag eine Zeile", "Aktuellen Entwurf erneut verwenden",
            "Anlegen ist fehlgeschlagen.", "Der Speichervorgang kann bereits wirksam sein. Bitte zuerst aktualisieren.",
            "Aktualisiert. Prüfen Sie die Liste und bestätigen Sie die erneute Verwendung des Entwurfs ausdrücklich.",
            "Exportformat", "Markdown", "JSON", "CSV", "Vorschau vorbereiten", "Text in Zwischenablage kopieren",
            "Textvorschau ist bereit.", "Exportvorschau ist nicht verfügbar.", "Die Zwischenablage ist nicht verfügbar.",
            "Text wurde in die Zwischenablage kopiert.", "Text konnte nicht in die Zwischenablage kopiert werden.",
            "Fragestellung bearbeiten", "Fragestellung speichern", "Fragestellung gespeichert.",
            "Speichern nicht bestätigt. Bitte aktualisieren und die Fragestellung prüfen.",
            "Versuchsaufbau bearbeiten", "Versuchsaufbau speichern", "Versuchsaufbau gespeichert.",
            "Speichern nicht bestätigt. Bitte aktualisieren und den Versuchsaufbau prüfen.",
            "Software- und Datenversion bearbeiten", "Versionen speichern", "Beide Versionen gespeichert.",
            "Speichern nicht bestätigt. Bitte aktualisieren und beide Versionen prüfen."),
        UiLanguage.English => new("Research experiments", "Refresh", "Loading experiments.",
            "No experiments are saved in this workspace yet.", "Experiments are ready.",
            "Experiments are currently unavailable.", "Unexpected error while loading experiments.",
            "Select an experiment to view its details.", "Kind", "Question", "Setup", "Software version",
            "Data version", "Measures", "Sources", "Reproduction steps", "Example", "Simulation", "Measurement",
            "Create experiment", "Select kind", "Create", "Experiment saved.",
            "Complete every required field; enter one step or source per line.", "Measure name", "Value", "Unit (optional)", "One item per line",
            "Use current draft again", "Create failed.", "The save may already have taken effect. Refresh before trying again.",
            "Refreshed. Review the list and explicitly confirm reuse of the draft.",
            "Export format", "Markdown", "JSON", "CSV", "Prepare preview", "Copy text to clipboard",
            "Text preview is ready.", "Export preview is unavailable.", "Clipboard is unavailable.",
            "Text was copied to the clipboard.", "Text could not be copied to the clipboard.",
            "Edit question", "Save question", "Question saved.",
            "Save not confirmed. Refresh to check the question.",
            "Edit setup", "Save setup", "Setup saved.",
            "Save not confirmed. Refresh to check the setup.",
            "Edit software and data versions", "Save versions", "Both versions saved.",
            "Save not confirmed. Refresh to check both versions."),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
