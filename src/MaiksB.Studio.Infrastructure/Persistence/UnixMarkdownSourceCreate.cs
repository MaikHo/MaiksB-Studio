using System.Runtime.InteropServices;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;
using Microsoft.Win32.SafeHandles;

namespace MaiksB.Studio.Persistence;

/// <summary>Creates one absent entry through a held parent directory. No replace, no recursive parent creation.</summary>
internal static class UnixMarkdownSourceCreate
{
    internal static MarkdownSourceCreateStatus Create(string managedRoot, SourceGrant expected, string relativePath,
        MarkdownSourceEntryKind kind, Func<bool> current, CancellationToken token,
        Action? ready, Func<Func<MarkdownSourceCreateStatus>, MarkdownSourceCreateStatus> underGrant)
    {
        if (!UnixMarkdownTarget.IsSupported) return MarkdownSourceCreateStatus.Unsupported;
        var segments = relativePath.Split('/');
        var name = segments[^1];
        bool created = false;
        try
        {
            using var parent = BindParent(out var rootId);
            var parentId = UnixMarkdownTarget.DirectoryIdentity(parent);
            if (rootId.Volume != parentId.Volume || !UnixMarkdownTarget.LocalSaveFileSystem(parent))
                return MarkdownSourceCreateStatus.Unsupported;
            bool SameParents()
            {
                using var visibleParent = BindParent(out var visibleRootId);
                return visibleRootId == rootId && UnixMarkdownTarget.DirectoryIdentity(visibleParent) == parentId;
            }

            ready?.Invoke();
            token.ThrowIfCancellationRequested();
            return underGrant(() =>
            {
                if (!current()) return MarkdownSourceCreateStatus.NotAuthorized;
                if (!SameParents()) return MarkdownSourceCreateStatus.Failed;
                token.ThrowIfCancellationRequested();
                if (!current()) return MarkdownSourceCreateStatus.NotAuthorized;
                if (kind == MarkdownSourceEntryKind.Directory)
                {
                    if (MkdirAt(parent, name, 511) != 0)
                        return Marshal.GetLastPInvokeError() == 17 ? MarkdownSourceCreateStatus.AlreadyExists : MarkdownSourceCreateStatus.Failed;
                    created = true;
                    using var entry = UnixMarkdownTarget.BindChildDirectory(parent, name);
                    using var visibleParent = BindParent(out _);
                    using var visible = UnixMarkdownTarget.BindChildDirectory(visibleParent, name);
                    return SameParents() && UnixMarkdownTarget.DirectoryIdentity(entry) == UnixMarkdownTarget.DirectoryIdentity(visible)
                        ? MarkdownSourceCreateStatus.Created : MarkdownSourceCreateStatus.OutcomeUnknown;
                }
                // Darwin ARM64 variadic openat(mode) has a different ABI. Reuse the
                // established descriptor-based no-replace draft-copy publisher with a
                // private CreateNew stage on the same volume; the outer source grant
                // transaction and bound parent revalidation remain in force.
                if (OperatingSystem.IsMacOS())
                {
                    var absoluteParent = segments.Length == 1 ? expected.Root
                        : Path.Combine(expected.Root, Path.Combine(segments[..^1]));
                    var publication = UnixMarkdownCopyPublisher.Publish(managedRoot, absoluteParent, name, [],
                        () => current() && SameParents(), token, null, publish => publish());
                    return publication switch
                    {
                        WorkspaceDatabaseFiles.TextFilePublicationStatus.Exported => MarkdownSourceCreateStatus.Created,
                        WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationExists => MarkdownSourceCreateStatus.AlreadyExists,
                        WorkspaceDatabaseFiles.TextFilePublicationStatus.NotAuthorized => MarkdownSourceCreateStatus.NotAuthorized,
                        WorkspaceDatabaseFiles.TextFilePublicationStatus.Cancelled => MarkdownSourceCreateStatus.Cancelled,
                        WorkspaceDatabaseFiles.TextFilePublicationStatus.OutcomeUnknown => MarkdownSourceCreateStatus.OutcomeUnknown,
                        WorkspaceDatabaseFiles.TextFilePublicationStatus.Unsupported or WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed => MarkdownSourceCreateStatus.Unsupported,
                        _ => MarkdownSourceCreateStatus.Failed
                    };
                }
                const int flags = 0x80000 | 0x20000 | 0x80 | 0x40 | 2;
                var fd = OpenAt(parent, name, flags, 438);
                if (fd < 0)
                    return Marshal.GetLastPInvokeError() == 17 ? MarkdownSourceCreateStatus.AlreadyExists : MarkdownSourceCreateStatus.Failed;
                created = true;
                using var file = new SafeFileHandle((IntPtr)fd, true);
                var identity = UnixMarkdownTarget.RegularIdentity(file);
                return SameParents() && UnixMarkdownTarget.VerifyNamedBytes(parent, name, [], identity)
                    ? MarkdownSourceCreateStatus.Created : MarkdownSourceCreateStatus.OutcomeUnknown;
            });
        }
        catch (OperationCanceledException) when (!created && token.IsCancellationRequested)
        { return MarkdownSourceCreateStatus.Cancelled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or EntryPointNotFoundException)
        { return created ? MarkdownSourceCreateStatus.OutcomeUnknown : MarkdownSourceCreateStatus.Failed; }

        SafeFileHandle BindParent(out MarkdownNativeObjectIdentity rootId)
        {
            var parent = UnixMarkdownTarget.BindDirectory(expected.Root);
            try
            {
                rootId = UnixMarkdownTarget.DirectoryIdentity(parent);
                foreach (var segment in segments[..^1])
                {
                    var child = UnixMarkdownTarget.BindChildDirectory(parent, segment);
                    parent.Dispose();
                    parent = child;
                    if (UnixMarkdownTarget.DirectoryIdentity(parent).Volume != rootId.Volume)
                        throw new IOException("Source crosses a mount boundary.");
                }
                return parent;
            }
            catch { parent.Dispose(); throw; }
        }
    }

#pragma warning disable SYSLIB1054
    [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    private static extern int MkdirAt(SafeFileHandle dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint mode);
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAt(SafeFileHandle dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, uint mode);
#pragma warning restore SYSLIB1054
}
