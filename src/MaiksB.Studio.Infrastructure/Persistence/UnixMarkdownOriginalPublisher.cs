using System.Runtime.InteropServices;
using System.Text.Json;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;
using Microsoft.Win32.SafeHandles;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Persistence;

/// <summary>Bounded exchange on a supported local Unix filesystem. The displaced inode is retained
/// in a private workspace directory; an external writer can still race. Never attempt a rollback exchange.</summary>
internal static class UnixMarkdownOriginalPublisher
{
    internal static MarkdownOriginalSaveResult Publish(string managedRoot, PreparedMarkdownSave candidate,
        Func<bool> isCurrent, CancellationToken token, Action? staged, Action? beforeExchange,
        Func<Func<MarkdownOriginalSaveResult>, MarkdownOriginalSaveResult> underGrant)
    {
        if (!UnixMarkdownTarget.IsSupported || candidate.Original.NativeIdentity is not { } expected)
            return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "native-platform-or-identity");
        var root = candidate.Original.Grant.Root;
        var path = candidate.Original.Identity.RelativePath;
        var name = path.Split('/')[^1];
        var bytes = candidate.CopyBytes();
        var originalBytes = System.Text.Encoding.UTF8.GetBytes(
            (candidate.Original.HasUtf8Bom ? "\uFEFF" : "") + candidate.Original.Content);
        using var target = UnixMarkdownTarget.Open(root, path);
        if (target.Identity != expected || target.ReadExact(originalBytes.Length, token) is not { } observed ||
            !observed.AsSpan().SequenceEqual(originalBytes)) return new(MarkdownOriginalSaveStatus.Conflict);
        if (!target.IsLocalSaveFileSystem)
            return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "filesystem");
        if (target.HasExtendedAttributes)
            return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "original-metadata");
        if ((target.Permissions & 0xE00) != 0)
            return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "special-permissions");
        // Directory rename authority must not silently bypass a read-only original.
        if ((target.Permissions & 0x80) == 0)
            return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "owner-read-only");
        using var privateRoot = UnixMarkdownTarget.BindDirectory(managedRoot);
        var privateIdentity = UnixMarkdownTarget.DirectoryIdentity(privateRoot);
        if (privateIdentity.Volume != expected.Parent.Volume) return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "workspace-volume");
        var stageName = $".maiksb-original-save-{Guid.NewGuid():N}";
        const string stageFile = "original.bin";
        const string recoveryManifest = "intent.json";
        var recovery = stageName + "/" + stageFile;
        MarkdownNativeObjectIdentity? stageIdentity = null, candidateIdentity = null, manifestIdentity = null;
        bool exchanged = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!isCurrent()) return new(MarkdownOriginalSaveStatus.NotAuthorized);
            if (MkdirAt(privateRoot, stageName, 448) != 0) return new(MarkdownOriginalSaveStatus.Failed);
            using var stage = UnixMarkdownTarget.BindChildDirectory(privateRoot, stageName);
            stageIdentity = UnixMarkdownTarget.DirectoryIdentity(stage);
            // This directory is inside controlled private workspace storage. Use the same
            // CreateNew/FileStream path as the established Unix draft-copy publisher on macOS;
            // Darwin ARM64 variadic openat(mode) is not a fixed P/Invoke signature.
            // Verify the visible directory and candidate inode before consuming the handle.
            using var stream = CreatePrivateStage(stageFile);
            var handle = stream.SafeFileHandle;
            candidateIdentity = UnixMarkdownTarget.RegularIdentity(handle);
            if (!SameStage() || UnixMarkdownTarget.NamedRegularIdentity(stage, stageFile) != candidateIdentity)
                return new(MarkdownOriginalSaveStatus.Failed);
            if (!UnixMarkdownTarget.MatchesOwnership(handle, target.Owner, target.Group))
                return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "stage-owner-group");
            if (!UnixMarkdownTarget.HasNoExtendedAttributes(handle))
                return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "stage-metadata");
            if (FChmod(handle, target.Permissions) != 0)
                return new(MarkdownOriginalSaveStatus.Unsupported, UnsupportedReason: "stage-mode");
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            // A restart can locate the source and compare recorded revisions, but intent alone
            // is not proof that the swap occurred. Keep the actual displaced file after exchange.
            using (var manifestStream = CreatePrivateStage(recoveryManifest))
            {
                manifestIdentity = UnixMarkdownTarget.RegularIdentity(manifestStream.SafeFileHandle);
                if (!SameStage() || UnixMarkdownTarget.NamedRegularIdentity(stage, recoveryManifest) != manifestIdentity)
                    return new(MarkdownOriginalSaveStatus.Failed);
                JsonSerializer.Serialize(manifestStream, new
                {
                    Schema = 1, WorkspaceId = candidate.Original.Identity.WorkspaceId,
                    SourceId = candidate.Original.Grant.SourceId, RelativePath = path,
                    ExpectedByteRevision = candidate.Original.ByteRevision,
                    CandidateByteRevision = candidate.NewByteRevision,
                    CreatedUtc = DateTimeOffset.UtcNow, State = "intent-only"
                });
                manifestStream.Flush(flushToDisk: true);
            }
            staged?.Invoke();
            token.ThrowIfCancellationRequested();

            FileStream CreatePrivateStage(string entry)
            {
                if (!SameStage()) throw new IOException("Private stage identity changed.");
                if (OperatingSystem.IsMacOS())
                    return new FileStream(Path.Combine(managedRoot, stageName, entry), new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                    });
                var fd = OpenAt(stage, entry, 0x80000 | 0x20000 | 0x80 | 0x40 | 2, 384);
                if (fd < 0) throw new IOException("Private stage could not be created.");
                var created = new SafeFileHandle((IntPtr)fd, true);
                try { return new FileStream(created, FileAccess.ReadWrite); }
                catch { created.Dispose(); throw; }
            }
            return underGrant(() =>
            {
                if (!isCurrent()) return new(MarkdownOriginalSaveStatus.NotAuthorized);
                if (!SameStage() || manifestIdentity is null || UnixMarkdownTarget.NamedRegularIdentity(stage, recoveryManifest) != manifestIdentity ||
                    !UnixMarkdownTarget.VerifyNamedBytes(stage, stageFile, bytes, candidateIdentity))
                    return new(MarkdownOriginalSaveStatus.Failed);
                try
                {
                    if (!target.StillNamesSameObject(root, path)) return new(MarkdownOriginalSaveStatus.Conflict);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
                { return new(MarkdownOriginalSaveStatus.Conflict); }
                token.ThrowIfCancellationRequested();
                if (!isCurrent()) return new(MarkdownOriginalSaveStatus.NotAuthorized);
                beforeExchange?.Invoke(); // Deterministic test checkpoint for the remaining race.
                // One atomic exchange; the actual displaced file remains in the private recovery entry.
                var rc = OperatingSystem.IsMacOS()
                    ? SwapDarwin(stage, stageFile, target.ParentHandle, name, 0x2)
                    : SwapLinux(stage, stageFile, target.ParentHandle, name, 0x2);
                if (rc != 0) return new(MarkdownOriginalSaveStatus.Failed);
                exchanged = true;
                // Cancellation after exchange is not proof of no effect. Verify independently.
                if (!SameStage() || !UnixMarkdownTarget.VerifyNamedBytes(stage, stageFile, originalBytes, expected.File))
                    return new(MarkdownOriginalSaveStatus.ConflictAfterExchange, recovery);
                using var visible = UnixMarkdownTarget.Open(root, path);
                if (visible.Identity.Root != expected.Root || visible.Identity.Parent != expected.Parent ||
                    visible.Identity.File != candidateIdentity ||
                    visible.ReadExact(bytes.Length, CancellationToken.None) is not { } current ||
                    !current.AsSpan().SequenceEqual(bytes) || !visible.StillNamesSameObject(root, path))
                    return new(MarkdownOriginalSaveStatus.OutcomeUnknown, recovery);
                return new(MarkdownOriginalSaveStatus.Saved, recovery, visible.Identity);
            });
        }
        catch (OperationCanceledException) when (!exchanged && token.IsCancellationRequested)
        { return new(MarkdownOriginalSaveStatus.Cancelled); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException or SqliteException or InvalidOperationException or System.Security.SecurityException)
        { return exchanged ? new(MarkdownOriginalSaveStatus.OutcomeUnknown, recovery) : new(MarkdownOriginalSaveStatus.Failed); }
        finally
        {
            // After any exchange, preserve the actual displaced entry. No blind retry or rollback.
            if (!exchanged && stageIdentity is not null)
            {
                try
                {
                    if (SameStage())
                    {
                        using var stage = UnixMarkdownTarget.BindChildDirectory(privateRoot, stageName);
                        if (candidateIdentity is not null && UnixMarkdownTarget.NamedRegularIdentity(stage, stageFile) == candidateIdentity)
                            _ = UnlinkAt(stage, stageFile, 0);
                        if (manifestIdentity is not null && UnixMarkdownTarget.NamedRegularIdentity(stage, recoveryManifest) == manifestIdentity)
                            _ = UnlinkAt(stage, recoveryManifest, 0);
                        _ = UnlinkAt(privateRoot, stageName, OperatingSystem.IsMacOS() ? 0x80 : 0x200);
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
                { /* Unknown staging identity: leave untouched. */ }
            }
        }

        bool SameStage()
        {
            using var visibleRoot = UnixMarkdownTarget.BindDirectory(managedRoot);
            if (UnixMarkdownTarget.DirectoryIdentity(visibleRoot) != privateIdentity) return false;
            using var visibleStage = UnixMarkdownTarget.BindChildDirectory(visibleRoot, stageName);
            return UnixMarkdownTarget.DirectoryIdentity(visibleStage) == stageIdentity;
        }
    }

#pragma warning disable SYSLIB1054
    [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    private static extern int MkdirAt(SafeFileHandle dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint mode);
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int OpenAt(SafeFileHandle dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, uint mode);
    [DllImport("libc", EntryPoint = "fchmod", SetLastError = true)]
    private static extern int FChmod(SafeFileHandle file, uint mode);
    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    private static extern int SwapLinux(SafeFileHandle from, [MarshalAs(UnmanagedType.LPUTF8Str)] string fromName,
        SafeFileHandle to, [MarshalAs(UnmanagedType.LPUTF8Str)] string toName, uint flags);
    [DllImport("libc", EntryPoint = "renameatx_np", SetLastError = true)]
    private static extern int SwapDarwin(SafeFileHandle from, [MarshalAs(UnmanagedType.LPUTF8Str)] string fromName,
        SafeFileHandle to, [MarshalAs(UnmanagedType.LPUTF8Str)] string toName, uint flags);
    [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    private static extern int UnlinkAt(SafeFileHandle dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);
#pragma warning restore SYSLIB1054
}
