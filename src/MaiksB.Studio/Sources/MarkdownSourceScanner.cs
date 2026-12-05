using System.Text;

namespace MaiksB.Studio.Sources;

/// <summary>Outcome of one bounded, read-only Markdown scan.</summary>
public enum ScanStatus
{
    /// <summary>Every eligible path was processed, including an empty source.</summary>
    Complete,
    /// <summary>A configured safety limit stopped the scan.</summary>
    Incomplete,
    /// <summary>The selected root or a required directory was unavailable.</summary>
    Unreachable,
    /// <summary>Access, decoding, link-root, or filesystem failure prevented a complete scan.</summary>
    Failed,
    /// <summary>The caller cancelled the scan.</summary>
    Cancelled
}

/// <summary>One Markdown file and its decoded UTF-8 text.</summary>
public sealed record MarkdownDocument(string RelativePath, string Content);

/// <summary>Result deliberately distinguishes a complete empty folder from every unsuccessful scan.</summary>
public sealed record MarkdownScanResult(ScanStatus Status, IReadOnlyList<MarkdownDocument> Documents, string? ErrorCode = null);

/// <summary>Limits for a single explicit source-folder scan.</summary>
public sealed record MarkdownScanLimits(int MaxDepth = 16, int MaxDirectories = 2_000, int MaxFiles = 10_000,
    long MaxFileBytes = 1_000_000, long MaxTotalBytes = 50_000_000);

/// <summary>Scans an explicitly selected local directory without following links or modifying files.</summary>
public sealed class MarkdownSourceScanner
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".md", ".markdown", ".mdown" };
    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
        { ".git", ".ssh", ".aws", ".azure", ".gnupg", ".config", ".secrets" };
    private static readonly HashSet<string> ExcludedFiles = new(StringComparer.OrdinalIgnoreCase)
        { ".env", "id_rsa", "id_ed25519", "credentials", "secrets.md", "secret.md" };
    private readonly MarkdownScanLimits _limits;

    /// <summary>Creates a scanner with conservative defaults or caller supplied test limits.</summary>
    public MarkdownSourceScanner(MarkdownScanLimits? limits = null)
    {
        _limits = limits ?? new MarkdownScanLimits();
        if (_limits.MaxDepth < 0 || _limits.MaxDirectories < 1 || _limits.MaxFiles < 1 ||
            _limits.MaxFileBytes < 1 || _limits.MaxTotalBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(limits), "Scan limits must be positive (depth may be zero).");
    }

    /// <summary>Scans one user-selected root. Any limit or I/O failure makes the result non-complete.</summary>
    public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default)
    {
        var documents = new List<MarkdownDocument>();
        long totalBytes = 0;
        var directories = 0;
        var files = 0;
        try
        {
            var fullRoot = Path.GetFullPath(root);
            if (!Directory.Exists(fullRoot)) return new(ScanStatus.Unreachable, documents, "root-unavailable");
            if (HasReparseComponent(fullRoot)) return new(ScanStatus.Failed, documents, "root-link-rejected");
            await Visit(fullRoot, fullRoot, 0);
            return new(ScanStatus.Complete, documents);
        }
        catch (OperationCanceledException) { return new(ScanStatus.Cancelled, Array.Empty<MarkdownDocument>(), "cancelled"); }
        catch (LimitException ex) { return new(ScanStatus.Incomplete, Array.Empty<MarkdownDocument>(), ex.Code); }
        catch (DirectoryNotFoundException) { return new(ScanStatus.Unreachable, Array.Empty<MarkdownDocument>(), "root-or-directory-unavailable"); }
        catch (UnauthorizedAccessException) { return new(ScanStatus.Failed, Array.Empty<MarkdownDocument>(), "access-denied"); }
        catch (IOException) { return new(ScanStatus.Failed, Array.Empty<MarkdownDocument>(), "io-error"); }
        catch (ArgumentException) { return new(ScanStatus.Failed, Array.Empty<MarkdownDocument>(), "invalid-root"); }

        async Task Visit(string directory, string basePath, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > _limits.MaxDepth) throw new LimitException("depth-limit");
            if (++directories > _limits.MaxDirectories) throw new LimitException("directory-limit");
            if (HasReparseComponent(directory)) return;
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = Directory.Exists(entry) ? (FileSystemInfo)new DirectoryInfo(entry) : new FileInfo(entry);
                var attrs = info.Attributes;
                if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if (!ExcludedDirectories.Contains(info.Name)) await Visit(entry, basePath, depth + 1);
                    continue;
                }
                if (!AllowedExtensions.Contains(Path.GetExtension(entry)) || ExcludedFiles.Contains(info.Name) || info.Name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)) continue;
                if (++files > _limits.MaxFiles) throw new LimitException("file-count-limit");
                var (content, byteCount) = await ReadBounded(entry, _limits.MaxFileBytes, _limits.MaxTotalBytes - totalBytes, cancellationToken);
                totalBytes += byteCount;
                documents.Add(new(Path.GetRelativePath(basePath, entry), content));
            }
        }
    }

    private async Task<(string Content, long Bytes)> ReadBounded(string path, long perFileLimit, long totalRemaining, CancellationToken cancellationToken)
    {
        if (HasReparseComponent(path)) throw new IOException("link changed during scan");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cap = Math.Min(perFileLimit, totalRemaining);
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, cap + 1 - output.Length)), cancellationToken);
            if (read == 0) break;
            output.Write(buffer, 0, read);
            if (output.Length > cap)
                throw new LimitException(totalRemaining <= perFileLimit ? "total-size-limit" : "file-size-limit");
        }
        try { return (new UTF8Encoding(false, true).GetString(output.ToArray()), output.Length); }
        catch (DecoderFallbackException) { throw new IOException("invalid UTF-8"); }
    }

    private static bool HasReparseComponent(string path)
    {
        var full = Path.GetFullPath(path);
        var current = new DirectoryInfo(Path.GetPathRoot(full)!);
        var relative = Path.GetRelativePath(current.FullName, full);
        if (relative == ".") return (current.Attributes & FileAttributes.ReparsePoint) != 0;
        foreach (var component in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (component is "." or "..") return true;
            current = new DirectoryInfo(Path.Combine(current.FullName, component));
            if (!current.Exists) return false;
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        }
        return false;
    }

    private sealed class LimitException(string code) : Exception { public string Code { get; } = code; }
}

/// <summary>Controls whether reconciliation may infer removals from a scan.</summary>
public static class MarkdownReconciliation
{
    /// <summary>Returns existing relative paths eligible for removal; only a complete scan can produce any.</summary>
    public static IReadOnlySet<string> RemovalsFor(MarkdownScanResult scan, IEnumerable<string> existingPaths)
    {
        if (scan.Status != ScanStatus.Complete) return new HashSet<string>(StringComparer.Ordinal);
        var present = scan.Documents.Select(document => document.RelativePath).ToHashSet(StringComparer.Ordinal);
        return existingPaths.Where(path => !present.Contains(path)).ToHashSet(StringComparer.Ordinal);
    }
}
