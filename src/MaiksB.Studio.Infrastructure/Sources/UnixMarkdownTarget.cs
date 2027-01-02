using System.Runtime.InteropServices;
using MaiksB.Studio.Core.Sources;
using Microsoft.Win32.SafeHandles;

namespace MaiksB.Studio.Infrastructure.Sources;

/// <summary>Read-only, descriptor-relative path walk and native object observation for explicit Markdown editing.
/// No rename, create, unlink, write or automatic alias resolution is available in this adapter.</summary>
internal sealed class UnixMarkdownTarget : IDisposable
{
    private const uint DirectoryKind = 0x4000;
    private const uint RegularKind = 0x8000;
    private const uint TypeMask = 0xF000;
    private readonly SafeFileHandle _parent;
    private readonly SafeFileHandle _file;
    private readonly NativeState _initial;

    internal MarkdownNativeEditIdentity Identity { get; }
    internal SafeFileHandle ParentHandle => _parent;
    internal uint Permissions => _initial.Mode & 0xFFF;
    internal uint Owner => _initial.Owner;
    internal uint Group => _initial.Group;
    internal long Size => _initial.Size;
    internal bool HasExtendedAttributes => !HasNoExtendedAttributes(_file);
    internal bool IsLocalSaveFileSystem => LocalSaveFileSystem(_file);
    internal string SyntheticMetadataProbe => $"fsSupported={IsLocalSaveFileSystem};xattrLength={ExtendedAttributes(_file)};attrs={SyntheticAttributeNames(_file)};aclOrAttr={HasExtendedAttributes};mode={Permissions:X};owner={Owner};group={Group}";
    // Only the synthetic CI fixtures call this diagnostic; no private paths or values are read or logged.
    private static string SyntheticAttributeNames(SafeFileHandle file)
    {
        var length = ExtendedAttributes(file);
        if (length <= 0 || length > 4096) return "(none-or-unavailable)";
        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            var count = OperatingSystem.IsMacOS() ? ListAttributesDarwin(file, buffer, (nuint)length, 0)
                : ListAttributesLinux(file, buffer, (nuint)length);
            if (count != length) return "(changed)";
            var bytes = new byte[(int)length];
            Marshal.Copy(buffer, bytes, 0, bytes.Length);
            return string.Join(",", System.Text.Encoding.UTF8.GetString(bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    internal static bool MatchesOwnership(SafeFileHandle file, uint owner, uint group)
    {
        var state = Observe(file, RegularKind);
        return state.Owner == owner && state.Group == group;
    }
    internal static bool HasNoExtendedAttributes(SafeFileHandle file)
    {
        if (ExtendedAttributes(file) != 0) return false;
        if (!OperatingSystem.IsMacOS()) return true; // Linux POSIX ACLs use xattrs.
        // Darwin extended ACLs are separate from extended attributes.
        var acl = GetAclDarwin(file, 0x100);
        if (acl == IntPtr.Zero) return Marshal.GetLastPInvokeError() == 2; // ENOENT: no ACL.
        if (acl == new IntPtr(-1)) return false;
        try { return GetAclEntryDarwin(acl, 0, out _) == -1 && Marshal.GetLastPInvokeError() == 22; }
        finally { _ = FreeAclDarwin(acl); }
    }
    private static long ExtendedAttributes(SafeFileHandle file) => OperatingSystem.IsMacOS()
        ? ListAttributesDarwin(file, IntPtr.Zero, 0, 0)
        : ListAttributesLinux(file, IntPtr.Zero, 0);

    internal static bool LocalSaveFileSystem(SafeFileHandle file)
    {
        var buffer = new byte[4096];
        var result = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? FStatFileSystemDarwinInode64(file, buffer) : FStatFileSystem(file, buffer);
        if (result != 0) return false;
        if (OperatingSystem.IsLinux())
            return BitConverter.ToInt64(buffer, 0) is 0xEF53 or 0x58465342 or 0x9123683E;
        // Darwin statfs f_fstypename follows f_fssubtype at offset 72 on the 64-bit ABI.
        var type = System.Text.Encoding.ASCII.GetString(buffer, 72, 16).Split('\0')[0];
        return type is "apfs" or "hfs";
    }

    internal static bool IsSupported => OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64 ||
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;

    private UnixMarkdownTarget(SafeFileHandle parent, SafeFileHandle file, MarkdownNativeObjectIdentity root,
        MarkdownNativeObjectIdentity parentIdentity, NativeState initial)
    {
        _parent = parent;
        _file = file;
        _initial = initial;
        Identity = new(root, parentIdentity, initial.Identity, initial.ChangedSeconds, initial.ChangedNanos,
            initial.ModifiedSeconds, initial.ModifiedNanos);
    }

    /// <summary>Opens every component with NOFOLLOW. Submounts and hardlinked/nonregular targets are rejected.</summary>
    internal static UnixMarkdownTarget Open(string absoluteRoot, string relativePath)
    {
        if (!IsSupported || !Path.IsPathFullyQualified(absoluteRoot) ||
            !MarkdownEditPathPolicy.IsAllowed(relativePath))
            throw new NotSupportedException("Unsupported native Markdown identity.");
        var rootParts = Path.GetFullPath(absoluteRoot).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (!MarkdownEditPathPolicy.IsAllowedRoot(absoluteRoot)) throw new IOException("Protected root.");
        var fileParts = relativePath.Split('/');
        SafeFileHandle? parent = null;
        SafeFileHandle? file = null;
        try
        {
            parent = OpenDirectoryAt(null, "/");
            foreach (var part in rootParts) Descend(part, null);
            var root = Observe(parent, DirectoryKind).Identity;
            foreach (var part in fileParts.SkipLast(1)) Descend(part, root.Volume);
            var parentIdentity = Observe(parent, DirectoryKind).Identity;
            if (parentIdentity.Volume != root.Volume) throw new IOException("Target crosses a source submount.");
            // O_NONBLOCK/O_NOCTTY prevent a FIFO wait/controlling terminal on a changed entry.
            // No data is read until fstat confirms an ordinary single-link file on the same volume.
            var named = Observe(parent, RegularKind, fileParts[^1]);
            if (named.LinkCount != 1 || named.Identity.Volume != root.Volume)
                throw new IOException("Unsupported named file identity.");
            file = OpenAt(parent, fileParts[^1], directory: false);
            var initial = Observe(file, RegularKind);
            if (initial != named || initial.LinkCount != 1 || initial.Identity.Volume != root.Volume)
                throw new IOException("Unsupported file identity.");
            var result = new UnixMarkdownTarget(parent, file, root, parentIdentity, initial);
            parent = null;
            file = null;
            return result;
        }
        finally { file?.Dispose(); parent?.Dispose(); }

        void Descend(string name, string? volume)
        {
            var next = OpenDirectoryAt(parent, name);
            try
            {
                if (volume is not null && Observe(next, DirectoryKind).Identity.Volume != volume)
                    throw new IOException("Target crosses a source submount.");
            }
            catch { next.Dispose(); throw; }
            parent?.Dispose();
            parent = next;
        }
    }

    internal byte[]? ReadExact(long expectedLength, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (expectedLength < 0 || expectedLength > new MarkdownScanLimits().MaxFileBytes ||
            expectedLength != _initial.Size) return null;
        var output = new byte[checked((int)expectedLength)];
        var total = 0;
        while (total < output.Length)
        {
            token.ThrowIfCancellationRequested();
            var count = RandomAccess.Read(_file, output.AsSpan(total), total);
            if (count == 0) return null;
            total += count;
        }
        Span<byte> extra = stackalloc byte[1];
        if (RandomAccess.Read(_file, extra, total) != 0 || Observe(_file, RegularKind) != _initial) return null;
        token.ThrowIfCancellationRequested();
        return output;
    }

    /// <summary>Reopens the visible path rather than trusting a previously acquired directory descriptor alone.</summary>
    internal bool StillNamesSameObject(string absoluteRoot, string relativePath)
    {
        using var current = Open(absoluteRoot, relativePath);
        return current.Identity == Identity && current._initial == _initial && Observe(_file, RegularKind) == _initial;
    }

    public void Dispose()
    {
        _file.Dispose();
        _parent.Dispose();
    }

    internal static SafeFileHandle BindDirectory(string path)
    {
        if (!IsSupported || !Path.IsPathFullyQualified(path)) throw new NotSupportedException("Unsupported native directory.");
        var handle = OpenDirectoryAt(null, "/");
        try
        {
            foreach (var part in Path.GetFullPath(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = OpenDirectoryAt(handle, part);
                handle.Dispose();
                handle = next;
            }
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    internal static SafeFileHandle BindChildDirectory(SafeFileHandle parent, string name) =>
        OpenDirectoryAt(parent, name);

    internal static MarkdownNativeObjectIdentity DirectoryIdentity(SafeFileHandle directory) => Observe(directory, DirectoryKind).Identity;
    internal static MarkdownNativeObjectIdentity RegularIdentity(SafeFileHandle file) => Observe(file, RegularKind).Identity;
    /// <summary>Only a live Linux anonymous staging descriptor may prove a zero-link regular identity.</summary>
    internal static MarkdownNativeObjectIdentity AnonymousRegularIdentity(SafeFileHandle file)
    {
        if (!OperatingSystem.IsLinux() || !IsSupported)
            throw new NotSupportedException("Anonymous staging is not supported.");
        var state = Observe(file, RegularKind, requireAnonymous: true);
        return state.Identity;
    }

    internal static MarkdownNativeObjectIdentity NamedRegularIdentity(SafeFileHandle directory, string name) =>
        Observe(directory, RegularKind, name).Identity;

    internal static bool VerifyNamedBytes(SafeFileHandle directory, string name, byte[] expected,
        MarkdownNativeObjectIdentity? expectedIdentity)
    {
        var named = Observe(directory, RegularKind, name);
        if (expectedIdentity is not null && named.Identity != expectedIdentity || named.Size != expected.LongLength) return false;
        using var file = OpenAt(directory, name, directory: false);
        if (Observe(file, RegularKind) != named) return false;
        var bytes = new byte[expected.Length];
        var total = 0;
        while (total < bytes.Length)
        {
            var count = RandomAccess.Read(file, bytes.AsSpan(total), total);
            if (count == 0) return false;
            total += count;
        }
        Span<byte> extra = stackalloc byte[1];
        return RandomAccess.Read(file, extra, total) == 0 && bytes.AsSpan().SequenceEqual(expected) &&
            Observe(file, RegularKind) == named && Observe(directory, RegularKind, name) == named;
    }

    private static SafeFileHandle OpenDirectoryAt(SafeFileHandle? parent, string name)
    {
        var handle = OpenAt(parent, name, directory: true);
        try { Observe(handle, DirectoryKind); return handle; }
        catch { handle.Dispose(); throw; }
    }

    private static SafeFileHandle OpenAt(SafeFileHandle? parent, string name, bool directory)
    {
        // Linux x64 asm-generic/fcntl.h; Darwin fcntl.h. No access to nonregular objects is requested for writing.
        var flags = OperatingSystem.IsLinux()
            ? 0x80000 | 0x20000 | 0x800 | 0x100 | (directory ? 0x10000 : 0)
            : 0x1000000 | 0x100 | 0x4 | 0x20000 | (directory ? 0x100000 : 0);
        var fd = parent is null ? OpenRoot(name, flags) : OpenRelative(parent, name, flags);
        if (fd < 0) throw new IOException("Native path could not be opened without following links.");
        return new SafeFileHandle((IntPtr)fd, ownsHandle: true);
    }

    private static NativeState Observe(SafeFileHandle handle, uint expectedKind, string? name = null, bool requireAnonymous = false)
    {
        var buffer = new byte[256];
        uint mode;
        uint links, owner, group;
        ulong inode;
        long size;
        long modifiedSeconds, changedSeconds, birthSeconds;
        uint modifiedNanos, changedNanos, birthNanos;
        string volume;
        if (!BitConverter.IsLittleEndian) throw new NotSupportedException("Unsupported native byte order.");
        if (OperatingSystem.IsLinux())
        {
            // Linux statx uses a fixed-width ABI. AT_EMPTY_PATH binds the observation to the open descriptor.
            const uint required = 0x7ff | 0x800 | 0x1000; // basic, birth time, mount ID
            if (StatX(handle, name ?? "", name is null ? 0x1000 : 0x100, required, buffer) != 0)
            {
                if (Marshal.GetLastPInvokeError() is 38 or 22) throw new NotSupportedException("Native identity API unavailable.");
                throw new IOException("Native identity information unavailable.");
            }
            if ((BitConverter.ToUInt32(buffer, 0) & required) != required)
                throw new NotSupportedException("Filesystem does not provide complete native identity information.");
            mode = BitConverter.ToUInt16(buffer, 28);
            links = BitConverter.ToUInt32(buffer, 16);
            owner = BitConverter.ToUInt32(buffer, 20);
            group = BitConverter.ToUInt32(buffer, 24);
            inode = BitConverter.ToUInt64(buffer, 32);
            size = BitConverter.ToInt64(buffer, 40);
            birthSeconds = BitConverter.ToInt64(buffer, 80);
            birthNanos = BitConverter.ToUInt32(buffer, 88);
            changedSeconds = BitConverter.ToInt64(buffer, 96);
            changedNanos = BitConverter.ToUInt32(buffer, 104);
            modifiedSeconds = BitConverter.ToInt64(buffer, 112);
            modifiedNanos = BitConverter.ToUInt32(buffer, 120);
            volume = FormattableString.Invariant($"linux:{BitConverter.ToUInt32(buffer, 136)}:{BitConverter.ToUInt32(buffer, 140)}:{BitConverter.ToUInt64(buffer, 144)}");
        }
        else
        {
            // Darwin 64-bit inode ABI; Intel exports fstat$INODE64, ARM64 has only the 64-bit ABI.
            var intel = RuntimeInformation.ProcessArchitecture == Architecture.X64;
            var result = name is null
                ? (intel ? FStatDarwinInode64(handle, buffer) : FStatDarwin(handle, buffer))
                : (intel ? FStatAtDarwinInode64(handle, name, buffer, 0x20) : FStatAtDarwin(handle, name, buffer, 0x20));
            if (result != 0) throw new IOException("Native identity information unavailable.");
            mode = BitConverter.ToUInt16(buffer, 4);
            links = BitConverter.ToUInt16(buffer, 6);
            owner = BitConverter.ToUInt32(buffer, 16);
            group = BitConverter.ToUInt32(buffer, 20);
            inode = BitConverter.ToUInt64(buffer, 8);
            size = BitConverter.ToInt64(buffer, 96);
            birthSeconds = BitConverter.ToInt64(buffer, 80);
            birthNanos = checked((uint)BitConverter.ToInt64(buffer, 88));
            modifiedSeconds = BitConverter.ToInt64(buffer, 48);
            modifiedNanos = checked((uint)BitConverter.ToInt64(buffer, 56));
            changedSeconds = BitConverter.ToInt64(buffer, 64);
            changedNanos = checked((uint)BitConverter.ToInt64(buffer, 72));
            volume = FormattableString.Invariant($"darwin:{BitConverter.ToUInt32(buffer, 0)}");
        }
        if (birthSeconds == 0 && birthNanos == 0)
            throw new NotSupportedException("Filesystem does not provide birth identity.");
        if ((mode & TypeMask) != expectedKind || inode == 0 ||
            (requireAnonymous ? links != 0 : links == 0) || size < 0 ||
            birthNanos >= 1_000_000_000 ||
            modifiedNanos >= 1_000_000_000 || changedNanos >= 1_000_000_000)
            throw new IOException("Unsupported native object.");
        return new(new(volume, inode, birthSeconds, birthNanos), links, size, modifiedSeconds, modifiedNanos, changedSeconds, changedNanos, mode, owner, group);
    }

    private sealed record NativeState(MarkdownNativeObjectIdentity Identity, uint LinkCount, long Size,
        long ModifiedSeconds, uint ModifiedNanos, long ChangedSeconds, uint ChangedNanos, uint Mode, uint Owner, uint Group);

#pragma warning disable SYSLIB1054
    [DllImport("libc", EntryPoint = "flistxattr", SetLastError = true)]
    private static extern long ListAttributesLinux(SafeFileHandle file, IntPtr list, nuint size);
    [DllImport("libc", EntryPoint = "flistxattr", SetLastError = true)]
    private static extern long ListAttributesDarwin(SafeFileHandle file, IntPtr list, nuint size, int options);
    [DllImport("libc", EntryPoint = "acl_get_fd_np", SetLastError = true)]
    private static extern IntPtr GetAclDarwin(SafeFileHandle file, int type);
    [DllImport("libc", EntryPoint = "acl_get_entry", SetLastError = true)]
    private static extern int GetAclEntryDarwin(IntPtr acl, int entryId, out IntPtr entry);
    [DllImport("libc", EntryPoint = "acl_free", SetLastError = true)]
    private static extern int FreeAclDarwin(IntPtr acl);
    [DllImport("libc", EntryPoint = "fstatfs$INODE64", SetLastError = true)]
    private static extern int FStatFileSystemDarwinInode64(SafeFileHandle file, [Out] byte[] buffer);
    [DllImport("libc", EntryPoint = "fstatfs", SetLastError = true)]
    private static extern int FStatFileSystem(SafeFileHandle file, [Out] byte[] buffer);
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenRoot([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenRelative(SafeFileHandle parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int StatX(SafeFileHandle fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags,
        uint mask, [Out] byte[] buffer);
    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static extern int FStatDarwin(SafeFileHandle fd, [Out] byte[] buffer);
    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    private static extern int FStatDarwinInode64(SafeFileHandle fd, [Out] byte[] buffer);
    [DllImport("libc", EntryPoint = "fstatat", SetLastError = true)]
    private static extern int FStatAtDarwin(SafeFileHandle fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [Out] byte[] buffer, int flags);
    [DllImport("libc", EntryPoint = "fstatat$INODE64", SetLastError = true)]
    private static extern int FStatAtDarwinInode64(SafeFileHandle fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [Out] byte[] buffer, int flags);
#pragma warning restore SYSLIB1054
}
