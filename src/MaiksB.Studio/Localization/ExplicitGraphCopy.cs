namespace MaiksB.Studio.Localization;

/// <summary>Labels for the explicit-link graph evidence; no similarity or live authority is implied.</summary>
public sealed record ExplicitGraphCopy(string Heading, string Description, string Complete, string Limited,
    string Edges, string Nodes, string Occurrences)
{
    /// <summary>Returns the current language labels.</summary>
    public static ExplicitGraphCopy For(UiLanguage language) => language == UiLanguage.Deutsch
        ? new("Explizite Links (Graph)", "Momentaufnahme beim Öffnen des Suchtreffers. Pfeile zeigen dokumentierte Links, keine Ähnlichkeit.",
            "Knoten: {0}, gerichtete Kanten: {1} (vollständige Projektion).",
            "Knoten: {0}, gerichtete Kanten: {1} (begrenzt oder mehrdeutig).",
            "Gerichtete Kanten", "Knoten und Textrevisionen", "Vorkommen")
        : new("Explicit links (graph)", "Snapshot when opening the search hit. Arrows show documented links, not similarity.",
            "Nodes: {0}, directed edges: {1} (complete projection).",
            "Nodes: {0}, directed edges: {1} (limited or ambiguous).",
            "Directed edges", "Nodes and text revisions", "Occurrences");
}
