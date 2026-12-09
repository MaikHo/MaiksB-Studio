using System.Security.Cryptography;
using System.Text;

namespace MaiksB.Studio.Core.Sources;

/// <summary>
/// Minimal identity and revision emitted by an authorized source-document open.
/// It contains no content, source root, grant, or proof of future authority.
/// </summary>
public sealed record OpenedSourceDocumentIdentity
{
    private OpenedSourceDocumentIdentity(string workspaceId, string sourceId, string relativePath, string revision)
    {
        WorkspaceId = workspaceId;
        SourceId = sourceId;
        RelativePath = relativePath;
        Revision = revision;
    }

    /// <summary>The workspace whose current grant was checked by the opening use case.</summary>
    public string WorkspaceId { get; }

    /// <summary>The source grant identity at the time of opening; not authorization.</summary>
    public string SourceId { get; }

    /// <summary>The canonical path relative to that source root.</summary>
    public string RelativePath { get; }

    /// <summary>The lowercase SHA-256 revision of the content actually read.</summary>
    public string Revision { get; }

    internal static bool TryCreate(string workspaceId, string sourceId, string relativePath, string revision,
        out OpenedSourceDocumentIdentity? identity)
    {
        identity = null;
        if (string.IsNullOrWhiteSpace(workspaceId) || string.IsNullOrWhiteSpace(sourceId) ||
            !SourceDocumentPathRules.IsCanonical(relativePath) || !IsSha256Revision(revision))
            return false;
        identity = new OpenedSourceDocumentIdentity(workspaceId, sourceId, relativePath, revision);
        return true;
    }

    internal static bool TryCreateFromContent(string workspaceId, string sourceId, string relativePath, string content,
        out OpenedSourceDocumentIdentity? identity)
    {
        ArgumentNullException.ThrowIfNull(content);
        return TryCreate(workspaceId, sourceId, relativePath, ComputeRevision(content), out identity);
    }

    internal static string ComputeRevision(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
    }

    private static bool IsSha256Revision(string revision) =>
        revision is { Length: 64 } && revision.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>
/// Canonical source-relative document-path rules. These identify a path, not a Markdown link target:
/// characters such as percent, query, fragment, and whitespace remain ordinary filename characters here.
/// </summary>
public static class SourceDocumentPathRules
{
    /// <summary>Returns whether a path is a canonical slash-separated relative document path.</summary>
    public static bool IsCanonical(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.StartsWith('\\') ||
            path.Contains('\\') || path.Any(char.IsControl))
            return false;

        var segments = path.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
            return false;

        var first = segments[0];
        return first.Length < 2 || first[1] != ':' ||
            !(first[0] is >= 'A' and <= 'Z' or >= 'a' and <= 'z');
    }
}
