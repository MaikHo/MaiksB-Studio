namespace MaiksB.Studio.Localization;

/// <summary>Labels for the explicit-link graph evidence; no similarity or live authority is implied.</summary>
public sealed record ExplicitGraphCopy(string Heading, string Description, string Complete, string Limited,
    string Edges, string Nodes, string Occurrences, string RevisionChanged, string RevisionMissing, string RevisionAmbiguous, string GapHeading, string GapDescription,
    string GapLimited, string GapMissing, string GapAmbiguous)
{
    /// <summary>Returns the current language labels.</summary>
    public static ExplicitGraphCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Explizite Links (Graph)", "Momentaufnahme beim Öffnen des Suchtreffers. Pfeile zeigen dokumentierte Links, keine Ähnlichkeit.",
            "Knoten: {0}, gerichtete Kanten: {1} (vollständige Projektion).",
            "Knoten: {0}, gerichtete Kanten: {1} (begrenzt oder mehrdeutig).",
            "Gerichtete Kanten", "Knoten und Textrevisionen", "Vorkommen",
            "{0}: Der letzte vollständige Scan enthält eine andere Textrevision.\nAngezeigt: {1}\nLetzter Scan: {2}\nDie Anzeige wurde nicht automatisch ersetzt.",
            "{0}: Im letzten vollständigen Scan nicht gefunden.\nAngezeigte Textrevision: {1}",
            "{0}: Im letzten vollständigen Scan mehrdeutig.\nAngezeigte Textrevision: {1}",
            "Offene Linkziele (Kandidaten)", "Nur explizite ausgehende Dokumentlinks dieser angezeigten Revision; nicht enthalten oder mehrdeutig im autorisierten Scan. Auch absichtlich ausgeschlossene Ziele fehlen im Scan. Kein Nachweis einer fehlenden Datei, fachlichen Wissenslücke oder eines Widerspruchs.",
            "Kandidatenliste begrenzt oder Scan-Identität unklar.",
            "{0} → {1}: nicht im Scan enthalten, Grund unbekannt ({2} Verweise).\nTextrevision: {3}",
            "{0} → {1}: im Scan mehrdeutig ({2} Verweise, {4} Treffer).\nTextrevision: {3}")
        : new("Explicit links (graph)", "Snapshot when opening the search hit. Arrows show documented links, not similarity.",
            "Nodes: {0}, directed edges: {1} (complete projection).",
            "Nodes: {0}, directed edges: {1} (limited or ambiguous).",
            "Directed edges", "Nodes and text revisions", "Occurrences",
            "{0}: Latest complete scan contains a different text revision.\nDisplayed: {1}\nLatest complete scan: {2}\nThe displayed document was not replaced automatically.",
            "{0}: Not found in the latest complete scan.\nDisplayed text revision: {1}",
            "{0}: Ambiguous in the latest complete scan.\nDisplayed text revision: {1}",
            "Unresolved link targets (candidates)", "Only explicit outgoing document links of this displayed revision; absent or ambiguous in the authorized scan. Intentionally excluded targets are also absent. Not proof of a missing file, semantic knowledge gap or contradiction.",
            "Candidate list limited or scan identity unclear.",
            "{0} → {1}: absent from scan, reason unknown ({2} links).\nText revision: {3}",
            "{0} → {1}: ambiguous in scan ({2} links, {4} matches).\nText revision: {3}");
}
