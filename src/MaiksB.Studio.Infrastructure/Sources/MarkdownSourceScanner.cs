using System.Text;
using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Scans an explicitly selected local directory without following links or modifying files.</summary>
public sealed partial class MarkdownSourceScanner : IMarkdownSourceScanner, IMarkdownSourceBrowser, IMarkdownEditSnapshotReader, IMarkdownBoundEditReader
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".md", ".markdown", ".mdown" };
    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
        { ".git", ".ssh", ".aws", ".azure", ".gnupg", ".config", ".secrets" };
    private static readonly HashSet<string> ExcludedFiles = new(StringComparer.OrdinalIgnoreCase)
        { ".env", "id_rsa", "id_ed25519", "credentials", "secrets.md", "secret.md",
            "id_rsa.txt", "id_ed25519.txt", "credentials.txt", "secrets.txt", "secret.txt" };
    private readonly MarkdownScanLimits _limits;
    private readonly SourceFormats _formatSupport;

    /// <summary>Creates a scanner with conservative defaults or caller supplied test limits.</summary>
    public MarkdownSourceScanner(MarkdownScanLimits? limits = null, IExplicitLinkResolver? resolver = null)
        : this(limits, SourceFormats.Markdown, resolver) { }

    private readonly IExplicitLinkResolver? _resolver;

    // A scan is evidence only once, and only as the exact object emitted by this scanner.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MarkdownScanResult, MarkdownSourceScanner>
        Completed = new();

    internal static IExplicitLinkResolver? ClaimResolver(MarkdownScanResult publication, SourceGrant grant) =>
        publication.TakeOriginalForIndex() is { } original && Completed.Remove(original, out var scanner) &&
        scanner._formatSupport == grant.Formats && original.Documents.SequenceEqual(publication.Documents)
            ? scanner._resolver : null;

    IMarkdownSourceScanner IMarkdownSourceScanner.ForFormats(SourceFormats formats) => ForFormats(formats);
    IMarkdownSourceBrowser IMarkdownSourceBrowser.ForFormats(SourceFormats formats) => ForFormats(formats);
    private MarkdownSourceScanner ForFormats(SourceFormats formats) =>
        formats == _formatSupport ? this : new MarkdownSourceScanner(_limits, formats, _resolver);

    internal MarkdownSourceScanner(MarkdownScanLimits? limits, SourceFormats formatSupport, IExplicitLinkResolver? resolver = null)
    {
        if (!Enum.IsDefined(formatSupport)) throw new ArgumentOutOfRangeException(nameof(formatSupport));
        _limits = limits ?? new MarkdownScanLimits();
        _formatSupport = formatSupport;
        _resolver = resolver;
        if (_limits.MaxDepth < 0 || _limits.MaxDirectories < 1 || _limits.MaxFiles < 1 ||
            _limits.MaxFileBytes < 1 || _limits.MaxTotalBytes < 1 || _limits.MaxInspectedEntries < 1)
            throw new ArgumentOutOfRangeException(nameof(limits), "Scan limits must be positive (depth may be zero).");
    }

    /// <summary>Scans off the caller/UI thread. Reports each inspected entry synchronously.</summary>
    public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default, IProgress<string>? inspectedEntries = null) =>
        Task.Run(() => ScanCoreAsync(root, cancellationToken, inspectedEntries), CancellationToken.None);

    private async Task<MarkdownScanResult> ScanCoreAsync(string root, CancellationToken cancellationToken, IProgress<string>? inspectedEntries)
    {
        long totalBytes = 0;
        var directories = 0;
        var files = 0;
        var entries = 0;
        string? fullRoot = null;
        var documents = new List<MarkdownDocument>();
        MarkdownScanResult Result(ScanStatus status, string? errorCode = null, IReadOnlyList<MarkdownDocument>? documents = null) =>
            new(status, documents ?? Array.Empty<MarkdownDocument>(), errorCode, fullRoot);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            fullRoot = Path.GetFullPath(root);
            FileAttributes rootAttributes;
            try { rootAttributes = File.GetAttributes(fullRoot); }
            catch (FileNotFoundException) { return Result(ScanStatus.Unreachable, "root-unavailable"); }
            catch (DirectoryNotFoundException) { return Result(ScanStatus.Unreachable, "root-unavailable"); }
            if ((rootAttributes & FileAttributes.Directory) == 0) return Result(ScanStatus.Failed, "root-not-directory");
            EnsureRegularPath(fullRoot);
            if (HasExcludedDirectoryComponent(fullRoot))
                return Result(ScanStatus.Excluded, "excluded-root");
            await Visit(fullRoot, fullRoot, 0);
            cancellationToken.ThrowIfCancellationRequested();
            var complete = Result(ScanStatus.Complete, documents: documents.AsReadOnly());
            if (_resolver != null) Completed.Add(complete, this);
            return complete;
        }
        catch (OperationCanceledException) { return Result(ScanStatus.Cancelled, "cancelled"); }
        catch (LimitException ex) { return Result(ScanStatus.Incomplete, ex.Code); }
        catch (DirectoryNotFoundException) { return Result(ScanStatus.Failed, "path-disappeared"); }
        catch (FileNotFoundException) { return Result(ScanStatus.Failed, "path-disappeared"); }
        catch (UnauthorizedAccessException) { return Result(ScanStatus.Failed, "access-denied"); }
        catch (IOException) { return Result(ScanStatus.Failed, "io-error"); }
        catch (ArgumentException) { return Result(ScanStatus.Failed, "invalid-root"); }
        catch (Exception) { return Result(ScanStatus.Failed, "scan-error"); }

        async Task Visit(string directory, string basePath, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > _limits.MaxDepth) throw new LimitException("depth-limit");
            if (++directories > _limits.MaxDirectories) throw new LimitException("directory-limit");
            EnsureRegularPath(directory);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++entries > _limits.MaxInspectedEntries) throw new LimitException("entry-count-limit");
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    inspectedEntries?.Report(entry);
                    continue;
                }
                inspectedEntries?.Report(entry);
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(entry);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!IsExcludedDirectory(name)) await Visit(entry, basePath, depth + 1);
                    continue;
                }
                // On supported runtimes, Device represents non-regular Unix objects such as FIFOs/sockets.
                if ((attributes & FileAttributes.Device) != 0 || !IsRegularFile(entry, attributes)) continue;
                if (!SupportsExtension(Path.GetExtension(entry)) || ExcludedFiles.Contains(name) || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)) continue;
                if (++files > _limits.MaxFiles) throw new LimitException("file-count-limit");
                var (content, byteCount) = await ReadBounded(entry, _limits.MaxFileBytes, _limits.MaxTotalBytes - totalBytes, cancellationToken);
                totalBytes += byteCount;
                documents.Add(new(Path.GetRelativePath(basePath, entry), content));
            }
        }
    }

    internal static bool AllowsPath(string path, SourceFormats formats) =>
        SourceDocumentPathRules.TryCanonicalizeNativeScanPath(path, out var canonical) &&
        !Path.GetFileName(canonical).StartsWith(".env.", StringComparison.OrdinalIgnoreCase) &&
        !canonical.Split('/').Any(ExcludedDirectories.Contains) && !ExcludedFiles.Contains(Path.GetFileName(canonical)) &&
        (AllowedExtensions.Contains(Path.GetExtension(path)) || formats == SourceFormats.MarkdownAndText &&
            string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase));

    private bool SupportsExtension(string extension) => AllowedExtensions.Contains(extension) ||
        _formatSupport == SourceFormats.MarkdownAndText &&
        string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase);

    private async Task<(string Content, long Bytes)> ReadBounded(string path, long perFileLimit, long totalRemaining, CancellationToken cancellationToken)
    {
        EnsureRegularPath(path);
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 || !IsRegularFile(path, attributes))
            throw new IOException("not a regular file");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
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

    private static bool IsExcludedDirectory(string? name) => name is not null && ExcludedDirectories.Contains(name);

    private static bool HasExcludedDirectoryComponent(string path)
    {
        var relative = Path.GetRelativePath(Path.GetPathRoot(path)!, path);
        return relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
            .Any(IsExcludedDirectory);
    }

    internal static bool IsRegularFile(string path, FileAttributes attributes)
    {
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) return false;
        if (OperatingSystem.IsWindows()) return true;
        if (!NativeUnixFileType.TryGetKind(path, out var kind))
            throw new IOException("path changed during inspection");
        return kind == NativeUnixFileType.RegularFile;
    }

    // Rechecking all components detects observed links/disappearance. It is not a handle-based race defense.
    private static void EnsureRegularPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var rootAttributes = File.GetAttributes(root);
        if ((rootAttributes & FileAttributes.ReparsePoint) != 0) throw new IOException("link in source path");
        var relative = Path.GetRelativePath(root, full);
        if (relative == ".") return;
        var components = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < components.Length; index++)
        {
            var component = components[index];
            if (component is "." or "..") throw new IOException("path traversal component");
            current = Path.Combine(current, component);
            var attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("link in source path");
            if (!OperatingSystem.IsWindows())
            {
                if (!NativeUnixFileType.TryGetKind(current, out var kind))
                    throw new IOException("path disappeared during inspection");
                if (kind == NativeUnixFileType.SymbolicLink)
                    throw new IOException("link in source path");
            }
            if (index < components.Length - 1 && (attributes & FileAttributes.Directory) == 0)
                throw new IOException("non-directory path component");
        }
    }

    /// <summary>Validates an explicit workspace directory with the scanner's no-link path checks.</summary>
    /// <summary>Rejects a selected source root that is missing, a link, or has a link component.</summary>
    /// <param name="path">The explicitly selected source path.</param>
    public static void ValidateExplicitRoot(string path) => EnsureRegularPath(Path.GetFullPath(path));

    private sealed class LimitException(string code) : Exception { public string Code { get; } = code; }

}

internal enum NativeUnixPlatform { Linux, MacOS, Other }

/// <summary>Small, explicitly supported lstat ABI layouts for the project's Linux/macOS 64-bit targets.</summary>
internal static class NativeUnixFileType
{
    internal const uint RegularFile = 0x8000;
    internal const uint SymbolicLink = 0xA000;
    private const uint TypeMask = 0xF000;

    internal static NativeUnixPlatform CurrentPlatform => OperatingSystem.IsLinux()
        ? NativeUnixPlatform.Linux
        : OperatingSystem.IsMacOS() ? NativeUnixPlatform.MacOS : NativeUnixPlatform.Other;

    internal static bool TryGetModeLayout(NativeUnixPlatform platform, System.Runtime.InteropServices.Architecture architecture,
        out int modeOffset, out bool modeIs16Bit)
    {
        modeOffset = 0;
        modeIs16Bit = false;
        switch (platform)
        {
            case NativeUnixPlatform.Linux when architecture == System.Runtime.InteropServices.Architecture.X64:
                modeOffset = 24;
                return true;
            case NativeUnixPlatform.MacOS when architecture == System.Runtime.InteropServices.Architecture.X64:
                modeOffset = 8;
                modeIs16Bit = true;
                return true;
            case NativeUnixPlatform.MacOS when architecture == System.Runtime.InteropServices.Architecture.Arm64:
                modeOffset = 4;
                modeIs16Bit = true;
                return true;
            default:
                return false;
        }
    }

    internal static bool TryGetKind(string path, out uint kind)
    {
        if (!TryGetModeLayout(CurrentPlatform, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
                out var modeOffset, out var modeIs16Bit))
        {
            kind = 0;
            return false;
        }

        var buffer = new byte[512];
        if (LStat(path, buffer) != 0)
        {
            kind = 0;
            return false;
        }
        var mode = modeIs16Bit ? BitConverter.ToUInt16(buffer, modeOffset) : BitConverter.ToUInt32(buffer, modeOffset);
        kind = mode & TypeMask;
        return true;
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int LStat(
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path,
        [System.Runtime.InteropServices.Out] byte[] buffer);
}
