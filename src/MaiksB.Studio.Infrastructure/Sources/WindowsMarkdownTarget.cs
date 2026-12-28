using System.Runtime.InteropServices;
using System.Text;
using MaiksB.Studio.Core.Sources;
using Microsoft.Win32.SafeHandles;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Observes the actual NTFS objects for a read-only Markdown snapshot. No mutation or
/// exclusive-write authority is conferred by this observation.</summary>
internal sealed class WindowsMarkdownTarget : IDisposable
{
    private const uint ReadAttributes = 0x80;
    private const uint GenericRead = 0x80000000;
    private const uint ShareRead = 1;
    private const uint ShareWrite = 2;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint FileTypeDisk = 1;
    private const int FileBasicInfoClass = 0;
    private readonly List<SafeFileHandle> _directories;
    private readonly SafeFileHandle _file;
    private readonly NativeState _initial;

    internal MarkdownNativeEditIdentity Identity { get; }
    internal static bool IsSupported => OperatingSystem.IsWindows();

    // Observe the identity of a caller-held regular-file handle; this does not acquire or confer write authority.
    internal static MarkdownNativeObjectIdentity RegularIdentity(SafeFileHandle file) => Observe(file, directory: false).Identity;

    private WindowsMarkdownTarget(List<SafeFileHandle> directories, SafeFileHandle file,
        MarkdownNativeObjectIdentity root, MarkdownNativeObjectIdentity parent, NativeState initial)
    {
        _directories = directories;
        _file = file;
        _initial = initial;
        Identity = new(root, parent, initial.Identity, initial.ChangedSeconds, initial.ChangedNanos,
            initial.ModifiedSeconds, initial.ModifiedNanos);
    }

    /// <summary>Local fixed NTFS only: hold every directory and observe the opened file, not just its name.</summary>
    internal static WindowsMarkdownTarget Open(string absoluteRoot, string relativePath)
    {
        if (!IsSupported || !Path.IsPathFullyQualified(absoluteRoot) ||
            !MarkdownEditPathPolicy.IsAllowedRoot(absoluteRoot) || !MarkdownEditPathPolicy.IsAllowed(relativePath))
            throw new NotSupportedException("Unsupported native Markdown identity.");
        var rootPath = Path.GetFullPath(absoluteRoot);
        var drive = Path.GetPathRoot(rootPath)!;
        // UNC, volume/device paths, removable and non-NTFS filesystems are not evidence of this ABI contract.
        if (drive.Length != 3 || !char.IsAsciiLetter(drive[0]) || drive[1] != ':' || drive[2] != '\\')
            throw new NotSupportedException("Unsupported volume path.");
        var driveInfo = new DriveInfo(drive);
        if (driveInfo.DriveType != DriveType.Fixed || !driveInfo.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Unsupported volume type.");

        var directories = new List<SafeFileHandle>();
        SafeFileHandle? file = null;
        try
        {
            var current = drive;
            var volume = BindDirectory().Identity.Volume;
            foreach (var part in rootPath[drive.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                if (BindDirectory().Identity.Volume != volume) throw new IOException("Source crosses a volume boundary.");
            }
            var root = Observe(directories[^1], directory: true).Identity;
            var segments = relativePath.Split('/');
            foreach (var part in segments.SkipLast(1))
            {
                current = Path.Combine(current, part);
                if (BindDirectory().Identity.Volume != root.Volume) throw new IOException("Target crosses a volume boundary.");
            }
            var parent = Observe(directories[^1], directory: true).Identity;
            current = Path.Combine(current, segments[^1]);
            file = OpenHandle(current, directory: false);
            var initial = Observe(file, directory: false);
            if (initial.Identity.Volume != root.Volume) throw new IOException("Target crosses a volume boundary.");
            var result = new WindowsMarkdownTarget(directories, file, root, parent, initial);
            directories = [];
            file = null;
            return result;

            NativeState BindDirectory()
            {
                var handle = OpenHandle(current, directory: true);
                directories.Add(handle);
                return Observe(handle, directory: true);
            }
        }
        finally
        {
            file?.Dispose();
            foreach (var directory in directories) directory.Dispose();
        }
    }

    internal byte[]? ReadExact(long expectedLength, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (expectedLength < 0 || expectedLength > new MarkdownScanLimits().MaxFileBytes || expectedLength != _initial.Size)
            return null;
        var bytes = new byte[checked((int)expectedLength)];
        var total = 0;
        while (total < bytes.Length)
        {
            token.ThrowIfCancellationRequested();
            var count = RandomAccess.Read(_file, bytes.AsSpan(total), total);
            if (count == 0) return null;
            total += count;
        }
        Span<byte> extra = stackalloc byte[1];
        if (RandomAccess.Read(_file, extra, total) != 0 || Observe(_file, directory: false) != _initial) return null;
        token.ThrowIfCancellationRequested();
        return bytes;
    }

    internal bool StillNamesSameObject(string absoluteRoot, string relativePath)
    {
        using var current = Open(absoluteRoot, relativePath);
        return current.Identity == Identity && current._initial == _initial && Observe(_file, directory: false) == _initial;
    }

    public void Dispose()
    {
        _file.Dispose();
        foreach (var directory in _directories) directory.Dispose();
    }

    private static SafeFileHandle OpenHandle(string path, bool directory)
    {
        // Retaining the handles without ShareDelete helps reject ordinary concurrent rename/delete.
        // This read-only Win32 path walk is not a native handle-relative mutation or a CAS contract.
        var handle = CreateFileW(path, directory ? ReadAttributes : GenericRead,
            directory ? ShareRead | ShareWrite : ShareRead, IntPtr.Zero, OpenExisting,
            OpenReparsePoint | (directory ? BackupSemantics : 0), IntPtr.Zero);
        try
        {
            if (handle.IsInvalid) throw new IOException("Unable to open the native Markdown target.");
            // Require the normalized name of the actual open handle. Do not silently accept aliases, including
            // short names to protected ancestors, nor a different path after an observed parent substitution.
            var actual = new StringBuilder(32768);
            var length = GetFinalPathNameByHandleW(handle, actual, (uint)actual.Capacity, 0);
            if (length == 0 || length >= actual.Capacity ||
                !actual.ToString().Equals("\\\\?\\" + Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Native target name differs from requested path.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    private static NativeState Observe(SafeFileHandle handle, bool directory)
    {
        if (GetFileType(handle) != FileTypeDisk || !GetFileInformationByHandle(handle, out var info) ||
            !GetFileInformationByHandleEx(handle, FileBasicInfoClass, out var basic, (uint)Marshal.SizeOf<FileBasicInfo>()))
            throw new IOException("Native Markdown identity unavailable.");
        // The drive name is only an admission check; the actual opened handle must also report NTFS.
        var fileSystem = new StringBuilder(261);
        if (!GetVolumeInformationByHandleW(handle, IntPtr.Zero, 0, out var serial, out _, out _,
                fileSystem, (uint)fileSystem.Capacity) || serial != info.VolumeSerial ||
            !fileSystem.ToString().Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Unconfirmed NTFS volume identity.");
        var attributes = (FileAttributes)info.Attributes;
        if (info.Attributes != basic.Attributes || (attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
            directory != attributes.HasFlag(FileAttributes.Directory) || (!directory && info.Links != 1))
            throw new IOException("Unsupported Markdown object type or alias.");
        var fileId = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
        if (fileId == 0 || basic.CreationTime <= 0 || basic.ChangeTime <= 0 || basic.LastWriteTime <= 0)
            throw new IOException("Incomplete native Markdown identity.");
        var birth = ToTimespec(basic.CreationTime);
        var change = ToTimespec(basic.ChangeTime);
        var modified = ToTimespec(basic.LastWriteTime);
        var identity = new MarkdownNativeObjectIdentity($"ntfs:{info.VolumeSerial:X8}", fileId, birth.Seconds, birth.Nanos);
        var size = checked((long)(((ulong)info.SizeHigh << 32) | info.SizeLow));
        return new(identity, size, change.Seconds, change.Nanos, modified.Seconds, modified.Nanos);
    }

    // Win32 FILETIME is in 100 ns units since 1601; equality only, not wall-clock ordering.
    private static (long Seconds, uint Nanos) ToTimespec(long ticks) =>
        (ticks / TimeSpan.TicksPerSecond, (uint)((ticks % TimeSpan.TicksPerSecond) * 100));

    private sealed record NativeState(MarkdownNativeObjectIdentity Identity, long Size,
        long ChangedSeconds, uint ChangedNanos, long ModifiedSeconds, uint ModifiedNanos);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low, High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint Attributes;
        public FileTime Creation, Access, Write;
        public uint VolumeSerial, SizeHigh, SizeLow, Links, FileIndexHigh, FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share,
        IntPtr attributes, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandleW(SafeFileHandle handle, IntPtr volumeName, uint volumeNameSize,
        out uint serial, out uint maximumComponentLength, out uint fileSystemFlags, StringBuilder fileSystem, uint fileSystemSize);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
        out FileBasicInfo information, uint size);
}
