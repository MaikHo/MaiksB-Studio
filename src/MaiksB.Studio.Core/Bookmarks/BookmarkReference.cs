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

    /// <summary>Creates a validated stored reference; it carries no authorization to reopen the document.</summary>
    public static bool TryCreate(WorkspaceId workspaceId, string sourceId, string relativePath, string revision,
        out BookmarkReference? reference)
    {
        reference = null;
        if (string.IsNullOrWhiteSpace(workspaceId.Value) || !Guid.TryParseExact(sourceId, "N", out _) ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(relativePath) || revision is not { Length: 64 } ||
            !revision.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
            return false;
        reference = new BookmarkReference(workspaceId, sourceId, relativePath, revision);
        return true;
    }

    /// <summary>Captures a bookmark reference from the minimal signal emitted by a successful authorized document open.</summary>
    /// <param name="openedDocument">The signal returned by the Browse or Search opening use case.</param>
    /// <param name="reference">The minimal reference when the opened identity is valid.</param>
    /// <returns><see langword="true"/> only when the signal has a valid workspace, source, canonical path, and revision.</returns>
    public static bool TryCapture(OpenedSourceDocumentIdentity? openedDocument, out BookmarkReference? reference)
    {
        reference = null;
        if (openedDocument is null ||
            !WorkspaceId.TryParse(openedDocument.WorkspaceId, out var workspaceId) ||
            string.IsNullOrWhiteSpace(openedDocument.SourceId) ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(openedDocument.RelativePath) ||
            openedDocument.Revision is not { Length: 64 } revision ||
            !revision.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
            return false;

        return TryCreate(workspaceId, openedDocument.SourceId, openedDocument.RelativePath, revision, out reference);
    }
}
