using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Bookmarks;

/// <summary>A minimal workspace- and source-relative reference to one verified document revision.</summary>
/// <remarks>
/// This value is only a reference candidate. It is not a grant, persisted bookmark row, or proof of current
/// authority. A later save or open operation must check the active workspace and source grant again.
/// </remarks>
public sealed record BookmarkReference
{
    private BookmarkReference(WorkspaceId workspaceId, string sourceId, string relativePath, string revision)
    {
        WorkspaceId = workspaceId;
        SourceId = sourceId;
        RelativePath = relativePath;
        Revision = revision;
    }

    /// <summary>The opaque identity of the workspace in which the document was opened.</summary>
    public WorkspaceId WorkspaceId { get; }

    /// <summary>The source grant identity; this is not itself authorization.</summary>
    public string SourceId { get; }

    /// <summary>The canonical path relative to the granted source root.</summary>
    public string RelativePath { get; }

    /// <summary>The lowercase SHA-256 revision of the document content that was actually opened.</summary>
    public string Revision { get; }

    /// <summary>Captures a bookmark reference only from a successful revision-checked open result for the supplied hit.
    /// This does not persist data or authorize a future save/open; those operations must revalidate the current grant.</summary>
    /// <param name="hit">The original workspace/source-relative hit that was opened.</param>
    /// <param name="opened">The result returned by <see cref="OpenSearchHit"/>.</param>
    /// <param name="reference">The minimal reference when the opened result still matches the original hit.</param>
    /// <returns><see langword="true"/> only when the hit, active grant, complete scan and opened revision agree.</returns>
    public static bool TryCapture(SearchHit hit, OpenSearchHitResult opened, out BookmarkReference? reference)
    {
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentNullException.ThrowIfNull(opened);
        reference = null;

        if (!WorkspaceId.TryParse(hit.WorkspaceId, out var workspaceId) ||
            string.IsNullOrWhiteSpace(hit.SourceId) ||
            !IsRelativePath(hit.RelativePath) ||
            string.IsNullOrWhiteSpace(hit.Revision) ||
            opened.Disposition != OpenSearchHitDisposition.Opened ||
            !string.Equals(opened.OpenedWorkspaceId, hit.WorkspaceId, StringComparison.Ordinal) ||
            opened.Grant is not { IsEnabled: true } grant ||
            !string.Equals(grant.SourceId, hit.SourceId, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(grant.Root) ||
            opened.Scan is not { Status: ScanStatus.Complete } scan ||
            !string.Equals(scan.SourcePath, grant.Root, StringComparison.Ordinal) ||
            opened.Document is not { } document ||
            !string.Equals(document.RelativePath, hit.RelativePath, StringComparison.Ordinal))
            return false;

        var matchingDocuments = scan.Documents.Where(item =>
            string.Equals(item.RelativePath, hit.RelativePath, StringComparison.Ordinal)).ToArray();
        if (matchingDocuments.Length != 1 ||
            !string.Equals(matchingDocuments[0].Content, document.Content, StringComparison.Ordinal) ||
            !string.Equals(DocumentRevision.Compute(document.Content), hit.Revision, StringComparison.Ordinal))
            return false;

        reference = new BookmarkReference(workspaceId, hit.SourceId, hit.RelativePath, hit.Revision);
        return true;
    }

    private static bool IsRelativePath(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.StartsWith('/') &&
        !path.StartsWith('\\') &&
        !path.Contains('\\') &&
        !path.Contains(':') &&
        path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not "..");
}
