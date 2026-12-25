namespace MaiksB.Studio.Localization;

/// <summary>Localized labels and outcome messages for the explicit two-document text comparison.</summary>
public sealed record DuplicateComparisonCopy(string Heading, string First, string Second, string Compare,
    string Hint, string Checking, string Identical, string Different, string Unavailable, string Changed,
    string NotAuthorized, string Cancelled, string Revision)
{
    /// <summary>Returns the labels and notices in the selected interface language.</summary>
    public static DuplicateComparisonCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Textduplikate prüfen", "Erstes Dokument", "Zweites Dokument", "Text vergleichen",
            "Wähle zwei verschiedene Dokumente dieser Quelle. Nur diese Texte werden geprüft; keine Ähnlichkeitssuche.",
            "Die gewählten Texte werden geprüft.", "Text beim Vergleich identisch (Duplikatkandidat, keine Zusammenführung).",
            "Beim Vergleich kein identischer Text gefunden.", "Die Prüfung konnte nicht abgeschlossen werden.",
            "Ein Dokument wurde während der Prüfung verändert. Bitte erneut vergleichen.",
            "Die Auswahl ist nicht mehr autorisiert.", "Vergleich abgebrochen.", "Geprüfte Textrevision")
        : new("Check for duplicate text", "First document", "Second document", "Compare text",
            "Select two different documents from this source. Only these texts are checked; no similarity search.",
            "Checking the selected texts.", "Text identical at the time of comparison (duplicate candidate, no merge).",
            "No identical text found during comparison.", "The comparison could not be completed.",
            "A document changed during the comparison. Please compare again.",
            "The selection is no longer authorized.", "Comparison cancelled.", "Checked text revision");
}
