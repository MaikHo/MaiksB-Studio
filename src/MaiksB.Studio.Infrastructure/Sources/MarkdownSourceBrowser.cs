using System.Text;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Metadata listing and single-document opening share the import scanner's traversal policy.</summary>
public sealed partial class MarkdownSourceScanner
{
    /// <inheritdoc />
    public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default) =>
        Task.Run(() => ListCore(root, cancellationToken), CancellationToken.None);

    /// <inheritdoc />
    public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => OpenCore(root, candidate, cancellationToken), CancellationToken.None);

    private MarkdownDocumentListResult ListCore(string root, CancellationToken token)
    {
        var candidates = new List<MarkdownDocumentCandidate>();
        var directories = 0;
        var entries = 0;
        long totalBytes = 0;
        string? fullRoot = null;
        MarkdownDocumentListResult Result(ScanStatus status, string? error = null) => new(status, candidates.ToArray(), error, fullRoot);
        try
        {
            token.ThrowIfCancellationRequested();
            fullRoot = Path.GetFullPath(root);
            var rootAttributes = File.GetAttributes(fullRoot);
            if ((rootAttributes & FileAttributes.Directory) == 0) return Result(ScanStatus.Failed, "root-not-directory");
            EnsureRegularPath(fullRoot);
            if (HasExcludedDirectoryComponent(fullRoot)) return Result(ScanStatus.Excluded, "excluded-root");
            Visit(fullRoot, 0);
            token.ThrowIfCancellationRequested();
            return Result(ScanStatus.Complete);
        }
        catch (OperationCanceledException) { return Result(ScanStatus.Cancelled, "cancelled"); }
        catch (ListLimitException error) { return Result(ScanStatus.Incomplete, error.Code); }
        catch (FileNotFoundException) { return Result(ScanStatus.Unreachable, "root-unavailable"); }
        catch (DirectoryNotFoundException) { return Result(ScanStatus.Unreachable, "root-unavailable"); }
        catch (UnauthorizedAccessException) { return Result(ScanStatus.Failed, "access-denied"); }
        catch (IOException) { return Result(ScanStatus.Failed, "source-read-failed"); }
        catch (ArgumentException) { return Result(ScanStatus.Failed, "invalid-root"); }
        catch (Exception) { return Result(ScanStatus.Failed, "source-read-failed"); }

        void Visit(string directory, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > _limits.MaxDepth) throw new ListLimitException("depth-limit");
            if (++directories > _limits.MaxDirectories) throw new ListLimitException("directory-limit");
            EnsureRegularPath(directory);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();
                if (++entries > _limits.MaxInspectedEntries) throw new ListLimitException("entry-count-limit");
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                var name = Path.GetFileName(entry);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!IsExcludedDirectory(name)) Visit(entry, depth + 1);
                    continue;
                }
                if ((attributes & FileAttributes.Device) != 0 || !IsRegularFile(entry, attributes) ||
                    !SupportsExtension(Path.GetExtension(entry)) ||
                    ExcludedFiles.Contains(name) || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)) continue;
                var relative = Path.GetRelativePath(fullRoot!, entry);
                if (!IsSafeNativeRelativeCandidate(relative)) continue;
                var length = new FileInfo(entry).Length;
                if (length < 0 || length > _limits.MaxFileBytes) throw new ListLimitException("file-size-limit");
                if (length > _limits.MaxTotalBytes - totalBytes) throw new ListLimitException("total-size-limit");
                if (candidates.Count >= _limits.MaxFiles) throw new ListLimitException("file-count-limit");
                candidates.Add(new MarkdownDocumentCandidate(ToCanonicalRelativePath(relative), length));
                totalBytes += length;
            }
        }
    }

    /// <inheritdoc />
    public Task<byte[]?> ReadEditBytesAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken cancellationToken) =>
        Task.Run(() => OpenBytesCore(root, candidate, cancellationToken, markdownOnly: true), CancellationToken.None);

    /// <inheritdoc />
    public Task<MarkdownEditByteRead?> ReadBoundEditAsync(string root, MarkdownDocumentCandidate candidate,
        CancellationToken cancellationToken) => Task.Run<MarkdownEditByteRead?>(() =>
    {
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();
        var fullRoot = Path.GetFullPath(root);
        if (!MarkdownEditPathPolicy.IsAllowed(candidate.RelativePath) || !MarkdownEditPathPolicy.IsAllowedRoot(fullRoot) ||
            candidate.Length < 0 || candidate.Length > Math.Min(_limits.MaxFileBytes, _limits.MaxTotalBytes)) return null;
        if (!UnixMarkdownTarget.IsSupported && !WindowsMarkdownTarget.IsSupported)
        {
            // Unsupported platforms can still show a draft, but provide no native identity for a future commit.
            var draftBytes = OpenBytesCore(root, candidate, cancellationToken, markdownOnly: true);
            return draftBytes is null ? null : new MarkdownEditByteRead(draftBytes, null);
        }
        try
        {
            if (WindowsMarkdownTarget.IsSupported)
            {
                using var observed = WindowsMarkdownTarget.Open(fullRoot, candidate.RelativePath);
                var observedBytes = observed.ReadExact(candidate.Length, cancellationToken);
                if (observedBytes is null || !observed.StillNamesSameObject(fullRoot, candidate.RelativePath)) return null;
                cancellationToken.ThrowIfCancellationRequested();
                return new MarkdownEditByteRead(observedBytes, observed.Identity);
            }
            using var target = UnixMarkdownTarget.Open(fullRoot, candidate.RelativePath);
            var bytes = target.ReadExact(candidate.Length, cancellationToken);
            if (bytes is null || !target.StillNamesSameObject(fullRoot, candidate.RelativePath)) return null;
            cancellationToken.ThrowIfCancellationRequested();
            return new MarkdownEditByteRead(bytes, target.Identity);
        }
        catch (Exception error) when (error is NotSupportedException or EntryPointNotFoundException or DllNotFoundException)
        {
            // Absence of native proof is not an edit permission; keep the existing read-only draft workflow.
            // Conflicting paths, links and actual I/O failures above do not enter this fallback.
            var draftBytes = OpenBytesCore(root, candidate, cancellationToken, markdownOnly: true);
            return draftBytes is null ? null : new MarkdownEditByteRead(draftBytes, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { return null; }
    }, CancellationToken.None);

    private MarkdownDocument? OpenCore(string root, MarkdownDocumentCandidate candidate, CancellationToken token)
    {
        var bytes = OpenBytesCore(root, candidate, token, markdownOnly: false);
        if (bytes is null) return null;
        try { return new MarkdownDocument(candidate.RelativePath, new UTF8Encoding(false, true).GetString(bytes)); }
        catch (DecoderFallbackException) { return null; }
    }

    private byte[]? OpenBytesCore(string root, MarkdownDocumentCandidate candidate, CancellationToken token, bool markdownOnly)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        token.ThrowIfCancellationRequested();
        var fullRoot = Path.GetFullPath(root);
        if (!IsSafeCanonicalRelativeCandidate(candidate.RelativePath) || HasExcludedDirectoryComponent(fullRoot)) return null;
        var segments = candidate.RelativePath.Split('/');
        if (segments.SkipLast(1).Any(IsExcludedDirectory) || ExcludedFiles.Contains(segments[^1]) ||
            segments[^1].StartsWith(".env.", StringComparison.OrdinalIgnoreCase)) return null;
        if (markdownOnly && (!MarkdownEditPathPolicy.IsAllowed(candidate.RelativePath) ||
            !MarkdownEditPathPolicy.IsAllowedRoot(fullRoot))) return null;
        var nativeRelativePath = candidate.RelativePath.Replace('/', Path.DirectorySeparatorChar);
        var path = Path.GetFullPath(Path.Combine(fullRoot, nativeRelativePath));
        if (!IsWithinRoot(fullRoot, path)) return null;
        EnsureRegularPath(fullRoot);
        EnsureRegularPath(path);
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 || !IsRegularFile(path, attributes)) return null;
        if (!SupportsExtension(Path.GetExtension(path))) return null;
        var info = new FileInfo(path);
        if (info.Length != candidate.Length || info.Length > _limits.MaxFileBytes || info.Length > _limits.MaxTotalBytes) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.SequentialScan);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var remaining = Math.Min(_limits.MaxFileBytes, _limits.MaxTotalBytes) + 1 - output.Length;
            var count = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (count == 0) break;
            output.Write(buffer, 0, count);
            if (output.Length > _limits.MaxFileBytes || output.Length > _limits.MaxTotalBytes) return null;
        }
        if (output.Length != candidate.Length) return null;
        // Repeat observed path checks after reading; this is deliberately not a link-race/handle guarantee.
        EnsureRegularPath(fullRoot);
        EnsureRegularPath(path);
        if (!IsRegularFile(path, File.GetAttributes(path)) || new FileInfo(path).Length != candidate.Length) return null;
        token.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    private static string ToCanonicalRelativePath(string relative) =>
        Path.DirectorySeparatorChar == '/' ? relative : relative.Replace(Path.DirectorySeparatorChar, '/');

    private static bool IsSafeNativeRelativeCandidate(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains('%') ||
            relative.Contains('\0') || relative.Contains(':') ||
            (Path.AltDirectorySeparatorChar != Path.DirectorySeparatorChar && relative.Contains(Path.AltDirectorySeparatorChar)) ||
            (!OperatingSystem.IsWindows() && relative.Contains('\\'))) return false;
        var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.None);
        return IsSafeSegments(segments);
    }

    private static bool IsSafeCanonicalRelativeCandidate(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.StartsWith('/') || relative.Contains('\\') ||
            relative.Contains('%') || relative.Contains('\0') || relative.Contains(':')) return false;
        return IsSafeSegments(relative.Split('/', StringSplitOptions.None));
    }

    private static bool IsSafeSegments(IEnumerable<string> segments)
    {
        return segments.All(segment => segment.Length > 0 && segment is not ("." or "..") &&
            !segment.Any(char.IsControl) && !segment.EndsWith(' ') && !segment.EndsWith('.') && !IsWindowsDeviceName(segment));
    }

    private static bool IsWindowsDeviceName(string segment)
    {
        var stem = segment.Split('.', 2)[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)) return true;
        return stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
            stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9';
    }

    private static bool IsWithinRoot(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !Path.IsPathRooted(relative);
    }

    private sealed class ListLimitException(string code) : Exception { public string Code { get; } = code; }
}
