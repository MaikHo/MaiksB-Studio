namespace MaiksB.Studio.Core.Sources;

/// <summary>Observed difference between a displayed text revision and a later complete scan.</summary>
public enum SourceRevisionDifferenceKind
{
    /// <summary>A unique matching relative path has a different text revision.</summary>
    Changed,
    /// <summary>No matching path occurs in the complete scan.</summary>
    Missing,
    /// <summary>Multiple matching paths occur in the complete scan.</summary>
    Ambiguous
}

/// <summary>Bounded evidence only; never grants permission to reopen or change a document.</summary>
public sealed record SourceRevisionObservation(string RelativePath, string DisplayedRevision,
    SourceRevisionDifferenceKind Kind, string? ScannedRevision)
{
    /// <summary>
    /// Compares the exact previously displayed identity against a supplied complete same-source scan.
    /// The caller must validate the current workspace, active grant, scan root and publication epoch.
    /// Null means no difference was established; it is not a freshness or live-filesystem guarantee.
    /// </summary>
    public static SourceRevisionObservation? Observe(OpenedSourceDocumentIdentity displayed, MarkdownScanResult scan)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        ArgumentNullException.ThrowIfNull(scan);
        if (scan.Status != ScanStatus.Complete) return null;
        var matches = scan.Documents.Where(document =>
            SourceDocumentPathRules.TryCanonicalizeNativeScanPath(document.RelativePath, out var canonical) &&
            string.Equals(canonical, displayed.RelativePath, StringComparison.Ordinal)).Take(2).ToArray();
        if (matches.Length != 1)
            return new(displayed.RelativePath, displayed.Revision,
                matches.Length == 0 ? SourceRevisionDifferenceKind.Missing : SourceRevisionDifferenceKind.Ambiguous, null);
        var revision = OpenedSourceDocumentIdentity.ComputeRevision(matches[0].Content);
        return string.Equals(revision, displayed.Revision, StringComparison.Ordinal)
            ? null : new(displayed.RelativePath, displayed.Revision, SourceRevisionDifferenceKind.Changed, revision);
    }
}
