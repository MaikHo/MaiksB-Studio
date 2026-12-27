using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Separate bounded byte-read capability for an explicitly selected Markdown editor target; no mutation API.</summary>
public interface IMarkdownEditSnapshotReader
{
    /// <summary>Reads exact original bytes from the checked candidate under the selected root, or returns no snapshot.</summary>
    Task<byte[]?> ReadEditBytesAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken cancellationToken);
}

/// <summary>Platform-scoped device/mount and inode identity; not a path or write authorization.</summary>
public sealed record MarkdownNativeObjectIdentity(string Volume, ulong FileId, long BirthSeconds, uint BirthNanos);

/// <summary>Observed root, parent and regular-file identities from a handle-bound read.</summary>
public sealed record MarkdownNativeEditIdentity(MarkdownNativeObjectIdentity Root,
    MarkdownNativeObjectIdentity Parent, MarkdownNativeObjectIdentity File, long ChangedSeconds, uint ChangedNanos,
    long ModifiedSeconds, uint ModifiedNanos);

/// <summary>Bounded bytes and optional native proof. A missing proof permits a draft only, never a native commit.</summary>
public sealed record MarkdownEditByteRead(byte[] Bytes, MarkdownNativeEditIdentity? NativeIdentity);

/// <summary>Optional capability for an edit-open read tied to native object identities.</summary>
public interface IMarkdownBoundEditReader
{
    /// <summary>Reads exact original bytes with native identity where supported, or fails closed on a conflicting path.</summary>
    Task<MarkdownEditByteRead?> ReadBoundEditAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken cancellationToken);
}

/// <summary>Exact opened source identity, original byte revision and decoded body. The BOM is separate metadata.</summary>
public sealed class MarkdownEditSnapshot
{
    internal MarkdownEditSnapshot(OpenedSourceDocumentIdentity identity, SourceGrant grant, string content,
        string byteRevision, bool hasUtf8Bom, MarkdownNativeEditIdentity? nativeIdentity)
    { Identity = identity; Grant = grant; Content = content; ByteRevision = byteRevision; HasUtf8Bom = hasUtf8Bom; NativeIdentity = nativeIdentity; }
    /// <summary>Original workspace/source/path and decoded search revision, never future write authority.</summary>
    public OpenedSourceDocumentIdentity Identity { get; }
    /// <summary>Exact grant version observed before and after the snapshot; subsequent actions must revalidate.</summary>
    public SourceGrant Grant { get; }
    /// <summary>Original UTF-8 text without a leading encoding BOM; all remaining characters and EOL are unchanged.</summary>
    public string Content { get; }
    /// <summary>Lowercase SHA-256 of every byte read, including the optional encoding BOM.</summary>
    public string ByteRevision { get; }
    /// <summary>Whether the exact input began with a UTF-8 BOM.</summary>
    public bool HasUtf8Bom { get; }
    /// <summary>Observed native identities, if supported; the writer must revalidate them before any commit.</summary>
    public MarkdownNativeEditIdentity? NativeIdentity { get; }
}

/// <summary>Explicit edit-open outcome. Only Opened exposes content; none authorizes a file mutation.</summary>
public enum MarkdownEditOpenDisposition
{
    /// <summary>Exact current grant and requested revision were observed.</summary>
    Opened,
    /// <summary>Missing explicit human action, stale/ambiguous grant, foreign workspace or read-only source.</summary>
    NotAuthorized,
    /// <summary>Displayed text or source path was changed or removed before the edit-open.</summary>
    Conflict,
    /// <summary>Unsupported format, invalid encoding or protected/ambiguous path.</summary>
    Unsupported,
    /// <summary>Source or reader unavailable; no text is returned.</summary>
    Unavailable,
    /// <summary>Operation was cancelled; no text is returned.</summary>
    Cancelled
}

/// <summary>Outcome of the explicit read-only edit snapshot operation.</summary>
public sealed record MarkdownEditOpenResult(MarkdownEditOpenDisposition Disposition, MarkdownEditSnapshot? Snapshot = null);

/// <summary>Revalidates the current owner and exact document identity, then obtains the original bytes without modifying any file.</summary>
public sealed class OpenMarkdownEditSnapshot(IMarkdownSourceBrowser browser, IMarkdownEditSnapshotReader reader)
{
    /// <summary>
    /// The caller must capture the currently opened document, its exact visible grant and a workspace owner.
    /// The host rechecks its activation and identity at UI handoff; this is not a CAS or a filesystem-write guarantee.
    /// </summary>
    public async Task<MarkdownEditOpenResult> ExecuteAsync(IWorkspaceSourceGrantReader session, string workspaceId,
        OpenedSourceDocumentIdentity identity, SourceGrant selected, IReadOnlyList<SourceGrant> scope,
        bool explicitlyRequested, Func<bool> isCurrent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(isCurrent);
        bool Current() => !cancellationToken.IsCancellationRequested && isCurrent();
        if (cancellationToken.IsCancellationRequested) return new(MarkdownEditOpenDisposition.Cancelled);
        if (!explicitlyRequested || !Current() || session.WorkspaceId != workspaceId || identity.WorkspaceId != workspaceId ||
            identity.SourceId != selected.SourceId || !selected.PermitsExplicitWrite || !SingleExact(scope, selected))
            return new(MarkdownEditOpenDisposition.NotAuthorized);
        if (!MarkdownEditPathPolicy.IsAllowed(identity.RelativePath) || !MarkdownEditPathPolicy.IsAllowedRoot(selected.Root))
            return new(MarkdownEditOpenDisposition.Unsupported);

        async Task<bool> CurrentGrant() => Current() && SingleExact(
            await session.ReadSourceGrantsAsync(workspaceId, cancellationToken).ConfigureAwait(false), selected) && Current();
        try
        {
            if (!await CurrentGrant().ConfigureAwait(false)) return Denied();
            var inventory = await browser.ForFormats(selected.Formats).ListAsync(selected.Root, cancellationToken).ConfigureAwait(false);
            if (!await CurrentGrant().ConfigureAwait(false)) return Denied();
            // Fail closed on incomplete or inconsistent inventory; absence or aliases never grant editor admission.
            if (inventory.Status != ScanStatus.Complete || inventory.SourcePath is null ||
                !SourcePathRules.SamePath(inventory.SourcePath, selected.Root)) return new(MarkdownEditOpenDisposition.Unavailable);
            var matches = inventory.Candidates.Where(item => item.RelativePath == identity.RelativePath).ToArray();
            if (matches.Length != 1) return new(matches.Length == 0 ? MarkdownEditOpenDisposition.Conflict : MarkdownEditOpenDisposition.Unsupported);
            if (matches[0].Length < 0 || matches[0].Length > new MarkdownScanLimits().MaxFileBytes)
                return new(MarkdownEditOpenDisposition.Unsupported);
            // No content read until exact grant, explicit intent and one exact inventory candidate are confirmed.
            if (!await CurrentGrant().ConfigureAwait(false)) return Denied();
            MarkdownNativeEditIdentity? nativeIdentity = null;
            byte[]? bytes;
            if (reader is IMarkdownBoundEditReader bound)
            {
                var bounded = await bound.ReadBoundEditAsync(selected.Root, matches[0], cancellationToken).ConfigureAwait(false);
                bytes = bounded?.Bytes;
                nativeIdentity = bounded?.NativeIdentity;
            }
            else bytes = await reader.ReadEditBytesAsync(selected.Root, matches[0], cancellationToken).ConfigureAwait(false);
            if (!await CurrentGrant().ConfigureAwait(false)) return Denied();
            if (bytes is null || bytes.LongLength != matches[0].Length) return new(MarkdownEditOpenDisposition.Conflict);
            // The original Browse revision includes a decoded BOM character when present. Compare before separating it.
            string decoded;
            try { decoded = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return new(MarkdownEditOpenDisposition.Unsupported); }
            if (OpenedSourceDocumentIdentity.ComputeRevision(decoded) != identity.Revision)
                return new(MarkdownEditOpenDisposition.Conflict);
            var hasBom = bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF });
            var body = hasBom ? decoded[1..] : decoded;
            var revision = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!await CurrentGrant().ConfigureAwait(false)) return Denied();
            return new(MarkdownEditOpenDisposition.Opened, new MarkdownEditSnapshot(identity, selected, body, revision, hasBom, nativeIdentity));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return new(MarkdownEditOpenDisposition.Cancelled); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { return new(MarkdownEditOpenDisposition.Unavailable); }

        MarkdownEditOpenResult Denied() => new(cancellationToken.IsCancellationRequested
            ? MarkdownEditOpenDisposition.Cancelled : MarkdownEditOpenDisposition.NotAuthorized);
    }

    private static bool SingleExact(IReadOnlyList<SourceGrant> grants, SourceGrant expected)
    {
        var matches = grants.Where(grant => grant.SourceId == expected.SourceId).ToArray();
        return matches.Length == 1 && matches[0] == expected && matches[0].PermitsExplicitWrite;
    }

}

/// <summary>Conservative, platform-neutral relative-path policy for the editor; actual filesystem checks remain infrastructure-owned.</summary>
public static class MarkdownEditPathPolicy
{
    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
        { ".git", ".ssh", ".aws", ".azure", ".gnupg", ".config", ".secrets" };
    private static readonly HashSet<string> ExcludedFiles = new(StringComparer.OrdinalIgnoreCase)
        { ".env", "id_rsa", "id_ed25519", "credentials", "secrets.md", "secret.md",
          "id_rsa.txt", "id_ed25519.txt", "credentials.txt", "secrets.txt", "secret.txt" };
    private static readonly HashSet<string> MarkdownExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".md", ".markdown", ".mdown" };

    /// <summary>Rejects unsafe, protected or unsupported relative Markdown identities before any edit-byte read.</summary>
    public static bool IsAllowed(string path) => IsAllowed(path, directory: false);

    /// <summary>Checks a non-root folder proposal without inspecting the filesystem.</summary>
    public static bool IsAllowedDirectory(string path) => IsAllowed(path, directory: true);

    private static bool IsAllowed(string path, bool directory)
    {
        if (!SourceDocumentPathRules.IsCanonicalIdentityPath(path) || path.Contains('\\') ||
            path.Contains('%') || path.Contains(':')) return false;
        var segments = path.Split('/');
        if (segments.Any(s => s.EndsWith(' ') || s.EndsWith('.') || IsDevice(s))) return false;
        if (segments.Any(IsProtectedName)) return false;
        return directory || MarkdownExtensions.Contains(Path.GetExtension(segments[^1]));
    }

    /// <summary>Applies protected-name exclusions to the selected absolute root itself, not only its descendants.</summary>
    public static bool IsAllowedRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return false;
        try
        {
            var segments = Path.GetFullPath(root).Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            // Windows can alias trailing spaces and dots; do not treat such a root as a safe editor target.
            return !segments.Any(segment => IsProtectedName(segment) ||
                OperatingSystem.IsWindows() && (segment.EndsWith(' ') || segment.EndsWith('.')));
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
        { return false; }
    }

    private static bool IsProtectedName(string segment) => ExcludedDirectories.Contains(segment) ||
        ExcludedFiles.Contains(segment) || segment.StartsWith(".env.", StringComparison.OrdinalIgnoreCase);

    private static bool IsDevice(string segment)
    {
        var stem = segment.Split('.', 2)[0];
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9');
    }
}
