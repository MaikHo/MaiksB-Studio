using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace MaiksB.Studio.Persistence;

/// <summary>Single-file removal by no-replace rename into a private same-volume recovery directory.
/// Never unlink source content; never automatically restore it. An external process can still race.</summary>
internal static class UnixMarkdownSourceDelete
{
    internal static MarkdownSourceDeleteResult Delete(string managedRoot, MarkdownEditSnapshot snapshot,
        Func<bool> current, CancellationToken token, Action? ready, Action? beforeMove,
        Func<Func<MarkdownSourceDeleteResult>, MarkdownSourceDeleteResult> underGrant)
    {
        if (OperatingSystem.IsWindows() || !UnixMarkdownTarget.IsSupported || snapshot.NativeIdentity is not { } expected)
            return new(MarkdownSourceDeleteStatus.Unsupported);
        var root = snapshot.Grant.Root;
        var path = snapshot.Identity.RelativePath;
        var name = path.Split('/')[^1];
        var bytes = Encoding.UTF8.GetBytes((snapshot.HasUtf8Bom ? "\uFEFF" : "") + snapshot.Content);
        using var origin = UnixMarkdownTarget.Open(root, path);
        if (origin.Identity != expected || origin.ReadExact(bytes.Length, token) is not { } actual ||
            !actual.AsSpan().SequenceEqual(bytes)) return new(MarkdownSourceDeleteStatus.Conflict);
        if (!origin.IsLocalSaveFileSystem || origin.HasExtendedAttributes ||
            (origin.Permissions & 0xE00) != 0 || (origin.Permissions & 0x80) == 0)
            return new(MarkdownSourceDeleteStatus.Unsupported);
        using var privateRoot = UnixMarkdownTarget.BindDirectory(managedRoot);
        var privateIdentity = UnixMarkdownTarget.DirectoryIdentity(privateRoot);
        if (privateIdentity.Volume != expected.Parent.Volume) return new(MarkdownSourceDeleteStatus.Unsupported);
        var stageName = $".maiksb-removed-{Guid.NewGuid():N}";
        const string fileName = "original.bin";
        const string manifest = "intent.json";
        var recovery = stageName + "/" + fileName;
        MarkdownNativeObjectIdentity? stageIdentity = null, manifestIdentity = null;
        bool moved = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!current()) return new(MarkdownSourceDeleteStatus.NotAuthorized);
            if (MkdirAt(privateRoot, stageName, 448) != 0) return new(MarkdownSourceDeleteStatus.Failed);
            using var stage = UnixMarkdownTarget.BindChildDirectory(privateRoot, stageName);
            stageIdentity = UnixMarkdownTarget.DirectoryIdentity(stage);
            if (!SameStage()) return new(MarkdownSourceDeleteStatus.Failed);
            // The path is within the existing controlled private workspace; check the bound
            // stage and exact named file around CreateNew (no variadic mode on Darwin ARM64).
            using (var stream = new FileStream(Path.Combine(managedRoot, stageName, manifest), new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                manifestIdentity = UnixMarkdownTarget.RegularIdentity(stream.SafeFileHandle);
                if (!SameStage() || UnixMarkdownTarget.NamedRegularIdentity(stage, manifest) != manifestIdentity)
                    return new(MarkdownSourceDeleteStatus.Failed);
                JsonSerializer.Serialize(stream, new
                {
                    Schema = 1, WorkspaceId = snapshot.Identity.WorkspaceId, SourceId = snapshot.Grant.SourceId,
                    RelativePath = path, ExpectedByteRevision = snapshot.ByteRevision,
                    CreatedUtc = DateTimeOffset.UtcNow, State = "intent-only"
                });
                stream.Flush(flushToDisk: true);
            }
            ready?.Invoke();
            token.ThrowIfCancellationRequested();
            return underGrant(() =>
            {
                if (!current()) return new(MarkdownSourceDeleteStatus.NotAuthorized);
                if (!SameStage() || UnixMarkdownTarget.NamedRegularIdentity(stage, manifest) != manifestIdentity)
                    return new(MarkdownSourceDeleteStatus.Failed);
                try
                {
                    if (!origin.StillNamesSameObject(root, path)) return new(MarkdownSourceDeleteStatus.Conflict);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
                { return new(MarkdownSourceDeleteStatus.Conflict); }
                token.ThrowIfCancellationRequested();
                if (!current()) return new(MarkdownSourceDeleteStatus.NotAuthorized);
                beforeMove?.Invoke(); // Test the residual external-writer race.
                if (UnixMarkdownSourceMove.MoveNoReplace(origin.ParentHandle, name, stage, fileName) != 0)
                    return new(MarkdownSourceDeleteStatus.Failed);
                moved = true;
                return SameStage() && UnixMarkdownTarget.VerifyNamedBytes(stage, fileName, bytes, expected.File)
                    ? new(MarkdownSourceDeleteStatus.Removed, recovery)
                    : new(MarkdownSourceDeleteStatus.OutcomeUnknown, recovery);
            });
        }
        catch (OperationCanceledException) when (!moved && token.IsCancellationRequested)
        { return new(MarkdownSourceDeleteStatus.Cancelled); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException or SqliteException or InvalidOperationException)
        { return moved ? new(MarkdownSourceDeleteStatus.OutcomeUnknown, recovery) : new(MarkdownSourceDeleteStatus.Failed); }
        finally
        {
            if (!moved && stageIdentity is not null)
            {
                try
                {
                    if (SameStage())
                    {
                        using var stage = UnixMarkdownTarget.BindChildDirectory(privateRoot, stageName);
                        if (manifestIdentity is not null && UnixMarkdownTarget.NamedRegularIdentity(stage, manifest) == manifestIdentity)
                            _ = UnlinkAt(stage, manifest, 0);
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
    [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    private static extern int UnlinkAt(SafeFileHandle dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags);
#pragma warning restore SYSLIB1054
}
