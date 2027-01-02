using System.Runtime.InteropServices;
using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;
using Microsoft.Win32.SafeHandles;

namespace MaiksB.Studio.Persistence;

/// <summary>Rename one bound regular file without replacement on supported local Unix volumes.
/// Native rename is not a compare-and-swap against non-cooperating external writers.</summary>
internal static class UnixMarkdownSourceMove
{
    internal static MarkdownSourceMoveStatus Move(MarkdownEditSnapshot snapshot, string destination,
        Func<bool> current, CancellationToken token, Action? ready,
        Func<Func<MarkdownSourceMoveStatus>, MarkdownSourceMoveStatus> underGrant)
    {
        if (!UnixMarkdownTarget.IsSupported || snapshot.NativeIdentity is not { } expected)
            return MarkdownSourceMoveStatus.Unsupported;
        var root = snapshot.Grant.Root;
        var path = snapshot.Identity.RelativePath;
        var name = path.Split('/')[^1];
        var segments = destination.Split('/');
        var newName = segments[^1];
        var bytes = Encoding.UTF8.GetBytes((snapshot.HasUtf8Bom ? "\uFEFF" : "") + snapshot.Content);
        bool moved = false;
        try
        {
            using var origin = UnixMarkdownTarget.Open(root, path);
            if (origin.Identity != expected || origin.ReadExact(bytes.Length, token) is not { } observed ||
                !observed.AsSpan().SequenceEqual(bytes)) return MarkdownSourceMoveStatus.Conflict;
            if (!origin.IsLocalSaveFileSystem || origin.HasExtendedAttributes ||
                (origin.Permissions & 0xE00) != 0 || (origin.Permissions & 0x80) == 0)
                return MarkdownSourceMoveStatus.Unsupported;
            using var parent = BindDestination(out var rootId);
            var parentId = UnixMarkdownTarget.DirectoryIdentity(parent);
            if (rootId != expected.Root || parentId.Volume != expected.Parent.Volume ||
                !UnixMarkdownTarget.LocalSaveFileSystem(parent)) return MarkdownSourceMoveStatus.Unsupported;
            bool SameDestinationParent()
            {
                using var visible = BindDestination(out var visibleRoot);
                return visibleRoot == rootId && UnixMarkdownTarget.DirectoryIdentity(visible) == parentId;
            }

            ready?.Invoke();
            token.ThrowIfCancellationRequested();
            return underGrant(() =>
            {
                if (!current()) return MarkdownSourceMoveStatus.NotAuthorized;
                if (!origin.StillNamesSameObject(root, path) || !SameDestinationParent())
                    return MarkdownSourceMoveStatus.Conflict;
                token.ThrowIfCancellationRequested();
                if (!current()) return MarkdownSourceMoveStatus.NotAuthorized;
                // These flags never replace a destination. Do not fall back to File.Move.
                var error = MoveNoReplace(origin.ParentHandle, name, parent, newName);
                if (error != 0) return error == 17 ?
                    MarkdownSourceMoveStatus.AlreadyExists : MarkdownSourceMoveStatus.Failed;
                moved = true;
                using var visible = UnixMarkdownTarget.Open(root, destination);
                return SameDestinationParent() && visible.Identity.Root == expected.Root &&
                    visible.Identity.Parent == parentId && visible.Identity.File == expected.File &&
                    UnixMarkdownTarget.VerifyNamedBytes(parent, newName, bytes, expected.File)
                    ? MarkdownSourceMoveStatus.Moved : MarkdownSourceMoveStatus.OutcomeUnknown;
            });
        }
        catch (OperationCanceledException) when (!moved && token.IsCancellationRequested)
        { return MarkdownSourceMoveStatus.Cancelled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or EntryPointNotFoundException)
        { return moved ? MarkdownSourceMoveStatus.OutcomeUnknown : MarkdownSourceMoveStatus.Conflict; }

        SafeFileHandle BindDestination(out MarkdownNativeObjectIdentity rootIdentity)
        {
            var parent = UnixMarkdownTarget.BindDirectory(root);
            try
            {
                rootIdentity = UnixMarkdownTarget.DirectoryIdentity(parent);
                foreach (var segment in segments[..^1])
                {
                    var child = UnixMarkdownTarget.BindChildDirectory(parent, segment);
                    parent.Dispose(); parent = child;
                    if (UnixMarkdownTarget.DirectoryIdentity(parent).Volume != rootIdentity.Volume)
                        throw new IOException("Destination crosses a source submount.");
                }
                return parent;
            }
            catch { parent.Dispose(); throw; }
        }
    }

    internal static int MoveNoReplace(SafeFileHandle from, string name, SafeFileHandle to, string destination)
    {
        var rc = OperatingSystem.IsMacOS() ? RenameDarwin(from, name, to, destination, 0x4)
            : RenameLinux(from, name, to, destination, 0x1);
        return rc == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

#pragma warning disable SYSLIB1054
    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    private static extern int RenameLinux(SafeFileHandle from, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        SafeFileHandle to, [MarshalAs(UnmanagedType.LPUTF8Str)] string destination, uint flags);
    [DllImport("libc", EntryPoint = "renameatx_np", SetLastError = true)]
    private static extern int RenameDarwin(SafeFileHandle from, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        SafeFileHandle to, [MarshalAs(UnmanagedType.LPUTF8Str)] string destination, uint flags);
#pragma warning restore SYSLIB1054
}
