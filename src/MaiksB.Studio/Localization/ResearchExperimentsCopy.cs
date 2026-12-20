namespace MaiksB.Studio.Localization;

/// <summary>Localized text for the read-only research experiment panel.</summary>
public sealed record ResearchExperimentsCopy(string Heading, string Refresh, string Loading, string Empty,
    string Ready, string Unavailable, string UnexpectedFailure, string SelectPrompt, string Kind,
    string Question, string Setup, string SoftwareVersion, string DataVersion, string Measures,
    string Sources, string ReproductionSteps, string Example, string Simulation, string Measurement)
{
    /// <summary>Returns panel labels in the selected language.</summary>
    public static ResearchExperimentsCopy For(UiLanguage language) => language switch
    {
        UiLanguage.Deutsch => new("Forschungsexperimente", "Aktualisieren", "Experimente werden geladen.",
            "In diesem Arbeitsbereich sind noch keine Experimente gespeichert.", "Experimente bereit.",
            "Experimente sind derzeit nicht verfügbar.", "Unerwarteter Fehler beim Laden der Experimente.",
            "Wählen Sie ein Experiment aus, um die Details anzuzeigen.", "Art", "Fragestellung", "Aufbau",
            "Softwareversion", "Datenversion", "Messgrößen", "Quellen", "Reproduktionsschritte",
            "Beispiel", "Simulation", "Messung"),
        UiLanguage.English => new("Research experiments", "Refresh", "Loading experiments.",
            "No experiments are saved in this workspace yet.", "Experiments are ready.",
            "Experiments are currently unavailable.", "Unexpected error while loading experiments.",
            "Select an experiment to view its details.", "Kind", "Question", "Setup", "Software version",
            "Data version", "Measures", "Sources", "Reproduction steps", "Example", "Simulation", "Measurement"),
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unknown interface language.")
    };
}
