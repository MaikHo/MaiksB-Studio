namespace MaiksB.Studio.Localization;

/// <summary>Localized labels and outcome messages for the explicit two-document text comparison.</summary>
public sealed record DuplicateComparisonCopy(string Heading, string First, string Second, string Compare,
    string Hint, string Checking, string Identical, string Different, string Unavailable, string Changed,
    string NotAuthorized, string Cancelled, string Revision, string Pin, string ClearPin, string Pinned, string Stale,
    string ReviewHeading, string ReviewHint, string ReviewReason, string PossibleGap, string PossibleContradiction,
    string ManualCandidate, string ReviewReferences, string ClearReview)
{
    /// <summary>Returns the labels and notices in the selected interface language.</summary>
    public static DuplicateComparisonCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Textduplikate prüfen", "Erstes Dokument", "Zweites Dokument", "Text vergleichen",
            "Wähle zwei verschiedene Dokumente. Für eine andere Quelle zuerst das erste Dokument merken und dann die Quelle wechseln. Nur die beiden Texte werden geprüft; keine Ähnlichkeitssuche.",
            "Die gewählten Texte werden geprüft.", "Text beim Vergleich identisch (Duplikatkandidat, keine Zusammenführung).",
            "Beim Vergleich kein identischer Text gefunden.", "Die Prüfung konnte nicht abgeschlossen werden.",
            "Ein Dokument wurde während der Prüfung verändert. Bitte erneut vergleichen.",
            "Die Auswahl ist nicht mehr autorisiert.", "Vergleich abgebrochen.", "Geprüfte Textrevision", "Erstes Dokument merken", "Merken aufheben", "Gemerktes Dokument",
            "Vergleich nicht mehr bestätigt. Bitte erneut vergleichen.",
            "Fachliche Prüfkandidaten (manuell)", "Ein Textvergleich beweist keine Wissenslücke und keinen Widerspruch. Begründe deine Vermutung selbst. Nur das aktuelle Paar ist belegt; der Entwurf bleibt flüchtig und kann bewusst kopiert werden.",
            "Eigene Begründung", "Mögliche Wissenslücke", "Möglicher Widerspruch", "Manueller Kandidat – fachlich ungeprüft",
            "Geprüfte Fundstellen zum Vergleichszeitpunkt", "Prüfkandidat verwerfen")
        : new("Check for duplicate text", "First document", "Second document", "Compare text",
            "Select two different documents. To use another source, pin the first document and then switch sources. Only these two texts are checked; no similarity search.",
            "Checking the selected texts.", "Text identical at the time of comparison (duplicate candidate, no merge).",
            "No identical text found during comparison.", "The comparison could not be completed.",
            "A document changed during the comparison. Please compare again.",
            "The selection is no longer authorized.", "Comparison cancelled.", "Checked text revision", "Pin first document", "Clear pin", "Pinned document",
            "Comparison no longer confirmed. Please compare again.",
            "Knowledge review candidates (manual)", "A text comparison is not proof of a knowledge gap or contradiction. Explain your own hypothesis. Only the current pair is evidenced; the draft is temporary and can be copied explicitly.",
            "Your reasoning", "Possible knowledge gap", "Possible contradiction", "Manual candidate – not verified",
            "Checked references at comparison time", "Discard review candidate");
}
