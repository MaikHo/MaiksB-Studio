namespace MaiksB.Studio.Core.Sources;

/// <summary>Outcome of one bounded, read-only Markdown scan.</summary>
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
    string? ErrorCode = null, string? SourcePath = null)
{
    private sealed class Publication(MarkdownScanResult original)
    {
        internal MarkdownScanResult? Owner;
        internal MarkdownScanResult? Original = original;
    }

    private Publication? Evidence { get; init; }

    internal MarkdownScanResult BindForIndex(string workspace, SourceGrant grant)
    {
        var evidence = new Publication(this);
        var bound = this with { Documents = Array.AsReadOnly(Documents.ToArray()),
            WorkspaceId = workspace, Grant = grant, Evidence = evidence };
        evidence.Owner = bound;
        return bound;
    }

    /// <summary>Consumes the original scanner result once. Copies cannot replay or rebind a publication.</summary>
    public MarkdownScanResult? TakeOriginalForIndex()
    {
        if (Evidence is null) return null;
        if (!ReferenceEquals(Evidence.Owner, this) ||
            Interlocked.Exchange(ref Evidence.Original, null) is not { } original ||
            original.ErrorCode != null || original.WorkspaceId != null || original.Grant != null)
            throw new InvalidOperationException("Ungültiger oder bereits verwendeter Scan.");
        return original;
    }

    /// <summary>Authority captured before scanning, required at index publication.</summary>
    public SourceGrant? Grant { get; init; }
    /// <summary>Workspace that authorized this scan.</summary>
    public string? WorkspaceId { get; init; }
}

/// <summary>Closed format selection for a single source.</summary>
public enum SourceFormats
{
    /// <summary>Default for legacy sources.</summary>
    Markdown,
    /// <summary>Markdown plus literal UTF-8 text.</summary>
    MarkdownAndText
}

/// <summary>Explicit access level for a source; omission never grants write authority.</summary>
public enum SourceAccessMode
{
    /// <summary>Default for all new, legacy and reactivated source grants.</summary>
    ReadOnly = 0,
    /// <summary>Explicitly selected by a human; file operations still require separate authorization.</summary>
    ReadWrite = 1
}

/// <summary>An explicitly authorized source root in one workspace.</summary>
public sealed record SourceGrant(string SourceId, string Root, bool IsEnabled,
    SourceFormats Formats = SourceFormats.Markdown, long Generation = 0)
{
    /// <summary>Stored access level; disabled sources are never writable.</summary>
    public SourceAccessMode AccessMode { get; init; } = SourceAccessMode.ReadOnly;

    /// <summary>Whether this grant permits consideration of an explicit human write request; not a file authorization.</summary>
    public bool PermitsExplicitWrite => IsEnabled && Generation >= 0 && Enum.IsDefined(Formats) &&
        AccessMode == SourceAccessMode.ReadWrite;

    /// <summary>Compares the authority version in addition to the caller's identity and path checks.</summary>
    public bool SameVersion(SourceGrant other) => Generation >= 0 && Generation == other.Generation &&
        Enum.IsDefined(Formats) && Formats == other.Formats &&
        Enum.IsDefined(AccessMode) && AccessMode == other.AccessMode;
}

/// <summary>Limits for a single explicit source-folder scan.</summary>
/// <param name="MaxDepth">Maximum directory traversal depth.</param>
/// <param name="MaxDirectories">Maximum visited directories.</param>
/// <param name="MaxFiles">Maximum accepted Markdown files.</param>
/// <param name="MaxFileBytes">Maximum bytes per file.</param>
/// <param name="MaxTotalBytes">Maximum bytes read across the scan.</param>
/// <param name="MaxInspectedEntries">Maximum entries inspected, including excluded entries.</param>
public sealed record MarkdownScanLimits(int MaxDepth = 16, int MaxDirectories = 2_000, int MaxFiles = 10_000,
    long MaxFileBytes = 1_000_000, long MaxTotalBytes = 50_000_000, int MaxInspectedEntries = 50_000);
