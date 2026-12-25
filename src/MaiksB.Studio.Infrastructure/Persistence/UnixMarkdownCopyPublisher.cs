using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace MaiksB.Studio.Persistence;

/// <summary>Separate new-file publication. Staging stays inside controlled workspace storage, never the chosen output directory.
/// Linux prefers anonymous staging and links from its live descriptor; macOS clones from the private named stage.
/// No existing destination is replaced.</summary>
internal static class UnixMarkdownCopyPublisher
{
    internal static WorkspaceDatabaseFiles.TextFilePublicationStatus Publish(string managedRoot, string directory,
        string name, byte[] bytes, Func<bool> mayPublish, CancellationToken token, Action? afterStaging,
        Func<Func<WorkspaceDatabaseFiles.TextFilePublicationStatus>, WorkspaceDatabaseFiles.TextFilePublicationStatus> underGrant)
    {
        if (OperatingSystem.IsWindows()) return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
        using var parent = UnixMarkdownTarget.BindDirectory(directory);
        var parentIdentity = UnixMarkdownTarget.DirectoryIdentity(parent);
        using var privateRoot = UnixMarkdownTarget.BindDirectory(managedRoot);
        var rootIdentity = UnixMarkdownTarget.DirectoryIdentity(privateRoot);
        // No path-based copy fallback across volumes. On unsupported clone/link filesystems return a safe failure.
        if (rootIdentity.Volume != parentIdentity.Volume)
            return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
        var stageName = $".maiksb-draft-copy-{Guid.NewGuid():N}";
        var stageDirectory = Path.Combine(managedRoot, stageName);
        var stagePath = Path.Combine(stageDirectory, "draft.tmp");
        MarkdownNativeObjectIdentity? ownedDirectory = null, ownedFile = null;
        bool published = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!mayPublish()) return WorkspaceDatabaseFiles.TextFilePublicationStatus.NotAuthorized;
            if (!SameParent() || !SameRoot()) return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
            if (OperatingSystem.IsLinux())
            {
                // Linux x64 O_TMPFILE | O_DIRECTORY (included in O_TMPFILE) | O_CLOEXEC | O_RDWR.
                // No O_EXCL: the live descriptor must remain linkable. Nothing is named until publication.
                var fd = OpenAnonymousAt(privateRoot, ".", 0x410000 | 0x80000 | 2, 384);
                var error = fd < 0 ? Marshal.GetLastPInvokeError() : 0;
                if (fd >= 0)
                {
                    using var handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
                    using var anonymousStream = new FileStream(handle, FileAccess.ReadWrite);
                    ownedFile = UnixMarkdownTarget.AnonymousRegularIdentity(handle);
                    if (ownedFile.Volume != rootIdentity.Volume || !SameRoot())
                        return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
                    return PublishFromStream(anonymousStream);
                }
                // Only known unsupported-operation results retain the previous private, named stage.
                // Permission, IO, resource and other ambiguous failures stop; never retry a failed publication.
                if (error is not (21 or 22 or 95))
                    return WorkspaceDatabaseFiles.TextFilePublicationStatus.Failed;
            }
            // Atomic exclusive directory creation at the actual managed-root handle. Its 0700 contents
            // are under the existing trusted workspace-storage boundary (not a user-selected arbitrary directory).
            if (MkdirAt(privateRoot, stageName, 448) != 0) return WorkspaceDatabaseFiles.TextFilePublicationStatus.Failed;
            using var stage = UnixMarkdownTarget.BindChildDirectory(privateRoot, stageName);
            ownedDirectory = UnixMarkdownTarget.DirectoryIdentity(stage);
            if (!SameRoot() || !StageDirectoryMatches()) return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
            using var stream = new FileStream(stagePath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
            ownedFile = UnixMarkdownTarget.RegularIdentity(stream.SafeFileHandle);
            if (!SameRoot() || !StageDirectoryMatches() || UnixMarkdownTarget.NamedRegularIdentity(stage, "draft.tmp") != ownedFile)
                return WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationNotAllowed;
            return PublishFromStream(stream);
        }
        catch (OperationCanceledException) when (!published && token.IsCancellationRequested)
        { return WorkspaceDatabaseFiles.TextFilePublicationStatus.Cancelled; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or
            EntryPointNotFoundException or DllNotFoundException or System.Security.SecurityException)
        { return published ? WorkspaceDatabaseFiles.TextFilePublicationStatus.OutcomeUnknown : WorkspaceDatabaseFiles.TextFilePublicationStatus.Failed; }
        finally
        {
            // Cleanup is limited to the atomically reserved private 0700 workspace directory. Never unlink
            // anything in the chosen output directory. Retain the staging data on an unknown identity.
            try
            {
                if (ownedDirectory is not null && SameRoot())
                {
                    using var stage = UnixMarkdownTarget.BindChildDirectory(privateRoot, stageName);
                    if (UnixMarkdownTarget.DirectoryIdentity(stage) == ownedDirectory &&
                        ownedFile is not null && UnixMarkdownTarget.NamedRegularIdentity(stage, "draft.tmp") == ownedFile)
                    {
                        if (UnlinkAt(stage, "draft.tmp", 0) == 0)
                            _ = UnlinkAt(privateRoot, stageName, OperatingSystem.IsMacOS() ? 0x80 : 0x200);
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or EntryPointNotFoundException)
            { /* Uncertain private staging remains untouched; it cannot overwrite an existing destination. */ }
        }

        WorkspaceDatabaseFiles.TextFilePublicationStatus PublishFromStream(FileStream stream)
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            afterStaging?.Invoke();
            token.ThrowIfCancellationRequested();
            return underGrant(() =>
            {
                if (!SameRoot() || !SameParent() || !mayPublish()) return WorkspaceDatabaseFiles.TextFilePublicationStatus.NotAuthorized;
                token.ThrowIfCancellationRequested();
                // Do not publish by a staging pathname, which an external rename could substitute.
                // Darwin fclonefileat takes a read-capable source fd and rejects existing destinations.
                // Linux linkat follows only the procfs reference to the still-open staging fd.
                int result;
                if (OperatingSystem.IsMacOS())
                    result = CloneFileAt(stream.SafeFileHandle, parent, name, 0x2);
                else
                    result = LinkFromDescriptor(-100, $"/proc/self/fd/{stream.SafeFileHandle.DangerousGetHandle().ToInt64()}",
                        parent, name, 0x400);
                var errno = result == 0 ? 0 : Marshal.GetLastPInvokeError();
                GC.KeepAlive(stream);
                if (result != 0)
                    return errno == 17 ? WorkspaceDatabaseFiles.TextFilePublicationStatus.DestinationExists
                        : WorkspaceDatabaseFiles.TextFilePublicationStatus.Failed;
                published = true;
                try
                {
                    if (!SameParent() || !UnixMarkdownTarget.VerifyNamedBytes(parent, name, bytes,
                        OperatingSystem.IsMacOS() ? null : ownedFile))
                        return WorkspaceDatabaseFiles.TextFilePublicationStatus.OutcomeUnknown;
                    return WorkspaceDatabaseFiles.TextFilePublicationStatus.Exported;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
                { return WorkspaceDatabaseFiles.TextFilePublicationStatus.OutcomeUnknown; }
            });
        }

        bool SameParent()
        {
            using var visible = UnixMarkdownTarget.BindDirectory(directory);
            return UnixMarkdownTarget.DirectoryIdentity(visible) == parentIdentity;
        }

        bool StageDirectoryMatches()
        {
            using var visible = UnixMarkdownTarget.BindDirectory(stageDirectory);
            return UnixMarkdownTarget.DirectoryIdentity(visible) == ownedDirectory;
        }

        bool SameRoot()
        {
            using var visible = UnixMarkdownTarget.BindDirectory(managedRoot);
            return UnixMarkdownTarget.DirectoryIdentity(visible) == rootIdentity;
        }
    }

#pragma warning disable SYSLIB1054
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAnonymousAt(SafeFileHandle directory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, uint mode);
    [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    private static extern int MkdirAt(SafeFileHandle directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint mode);
    [DllImport("libc", EntryPoint = "fclonefileat", SetLastError = true)]
    private static extern int CloneFileAt(SafeFileHandle source, SafeFileHandle destinationDirectory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destinationName, uint flags);
    [DllImport("libc", EntryPoint = "linkat", SetLastError = true)]
    private static extern int LinkFromDescriptor(int sourceDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string sourceName,
        SafeFileHandle destinationDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string destinationName, int flags);
    [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    private static extern int UnlinkAt(SafeFileHandle directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);
#pragma warning restore SYSLIB1054
}
