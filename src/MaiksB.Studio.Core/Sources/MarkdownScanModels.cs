namespace MaiksB.Studio.Core.Sources;

/// <summary>Outcome of one bounded, read-only Markdown and plain-text source scan.</summary>
public enum ScanStatus
{
    /// <summary>Every eligible path was processed, including an empty source.</summary>
    Complete,
    /// <summary>A configured safety limit stopped the scan.</summary>
    Incomplete,
    /// <summary>The selected root was unavailable before scanning began.</summary>
    Unreachable,
    /// <summary>The selected source root lies inside an excluded directory.</summary>
    Excluded,
    /// <summary>A filesystem or decoding failure prevented a complete scan.</summary>
    Failed,
    /// <summary>The caller cancelled the scan.</summary>
    Cancelled
}

/// <summary>One Markdown file and its decoded UTF-8 text.</summary>
/// <param name="RelativePath">Path relative to the explicitly granted source root.</param>
/// <param name="Content">Decoded text that passed the scanner's file limits.</param>
public sealed record MarkdownDocument(string RelativePath, string Content);

/// <summary>One bounded, validated Markdown path offered for explicit opening.</summary>
public sealed record MarkdownDocumentCandidate(string RelativePath, long Length);

/// <summary>Metadata-only result of listing a source; it never contains document text.</summary>
public sealed record MarkdownDocumentListResult(ScanStatus Status,
    IReadOnlyList<MarkdownDocumentCandidate> Candidates, string? ErrorCode = null, string? SourcePath = null);

/// <summary>Result that distinguishes a complete empty folder from an unsuccessful scan.</summary>
/// <param name="Status">The explicit scan outcome.</param>
/// <param name="Documents">Documents from the scan; incomplete results must not be reconciled.</param>
/// <param name="ErrorCode">Optional safe error category; it must not contain document content or private paths.</param>
/// <param name="SourcePath">The selected local root, used to bind a complete result to its grant.</param>
public sealed record MarkdownScanResult(ScanStatus Status, IReadOnlyList<MarkdownDocument> Documents,
    string? ErrorCode = null, string? SourcePath = null);

/// <summary>An explicitly authorized source root in one workspace.</summary>
public sealed record SourceGrant(string SourceId, string Root, bool IsEnabled);

/// <summary>Limits for a single explicit source-folder scan.</summary>
/// <param name="MaxDepth">Maximum directory traversal depth.</param>
/// <param name="MaxDirectories">Maximum visited directories.</param>
/// <param name="MaxFiles">Maximum accepted Markdown and plain-text files.</param>
/// <param name="MaxFileBytes">Maximum bytes per file.</param>
/// <param name="MaxTotalBytes">Maximum bytes read across the scan.</param>
/// <param name="MaxInspectedEntries">Maximum entries inspected, including excluded entries.</param>
public sealed record MarkdownScanLimits(int MaxDepth = 16, int MaxDirectories = 2_000, int MaxFiles = 10_000,
    long MaxFileBytes = 1_000_000, long MaxTotalBytes = 50_000_000, int MaxInspectedEntries = 50_000);
