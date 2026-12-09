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

    internal static bool TryCreate(string workspaceId, string sourceId, string canonicalRelativePath, string revision,
        out OpenedSourceDocumentIdentity? identity)
    {
        identity = null;
        if (string.IsNullOrWhiteSpace(workspaceId) || string.IsNullOrWhiteSpace(sourceId) ||
            !SourceDocumentPathRules.IsCanonicalIdentityPath(canonicalRelativePath) || !IsSha256Revision(revision))
            return false;
        identity = new OpenedSourceDocumentIdentity(workspaceId, sourceId, canonicalRelativePath, revision);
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
/// Separates raw platform-native scanner/index paths from slash-canonical document identities.
/// Identity paths are not Markdown link targets: percent, query, fragment, whitespace, and backslash can
/// remain ordinary filename characters. Native scan separators are converted only on the current platform.
/// </summary>
public static class SourceDocumentPathRules
{
    /// <summary>Returns whether a value is a canonical slash-separated identity path.</summary>
    public static bool IsCanonicalIdentityPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Any(char.IsControl))
            return false;

        var segments = path.Split('/');
        return segments.All(segment => segment.Length > 0 && segment is not "." and not "..");
    }

    /// <summary>
    /// Validates a raw path exactly as emitted by the current platform's scanner/index and returns its
    /// slash-canonical identity. On Unix, backslash is preserved as a filename character.
    /// </summary>
    public static bool TryCanonicalizeNativeScanPath(string nativePath, out string canonicalIdentityPath)
    {
        canonicalIdentityPath = string.Empty;
        if (string.IsNullOrWhiteSpace(nativePath) || nativePath.Any(char.IsControl))
            return false;

        var windows = OperatingSystem.IsWindows();
        if (nativePath.StartsWith('/') || windows && nativePath.StartsWith('\\'))
            return false;
        if (nativePath.Length >= 2 && char.IsAsciiLetter(nativePath[0]) && nativePath[1] == ':' &&
            (windows || nativePath.Length == 2 || nativePath[2] is '/' or '\\'))
            return false;

        var separators = windows ? new[] { '/', '\\' } : new[] { '/' };
        var segments = nativePath.Split(separators);
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
            return false;

        var identityPath = string.Join('/', segments);
        if (!IsCanonicalIdentityPath(identityPath))
            return false;
        canonicalIdentityPath = identityPath;
        return true;
    }
}
