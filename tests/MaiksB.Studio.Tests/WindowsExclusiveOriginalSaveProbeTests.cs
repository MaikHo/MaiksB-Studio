using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using MaiksB.Studio.Infrastructure.Sources;

namespace MaiksB.Studio.Tests;

/// <summary>Isolated NTFS capability probes, not a B-Studio source mutation or a crash-safe save adapter.</summary>
public sealed class WindowsExclusiveOriginalSaveProbeTests
{
    [Fact, Trait("Suite", "Integration")]
    public async Task ExclusiveOriginalHandleChecksIdentityAndRejectsCompetingOpenAndRename()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = EditorTestPaths.CreateDirectory("maiksb-ntfs-exclusive-");
        try
        {
            var source = root.CreateSubdirectory("source").FullName;
            var parent = Directory.CreateDirectory(Path.Combine(source, "folder")).FullName;
            var path = Path.Combine(parent, "original.md");
            var displaced = Path.Combine(root.FullName, "displaced.md");
            var displacedFolder = Path.Combine(root.FullName, "displaced-folder");
            var displacedRoot = Path.Combine(root.FullName, "displaced-root");
            var original = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("## Original\r\n**Text**\n😀 und mehr")).ToArray();
            var updated = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("## Änderung\r\n😀")).ToArray();
            await File.WriteAllBytesAsync(path, original);
            var scanner = new MarkdownSourceScanner();
            var opened = Assert.IsType<MaiksB.Studio.Core.Sources.MarkdownEditByteRead>(
                await scanner.ReadBoundEditAsync(source, new("folder/original.md", original.Length), default));
            Assert.NotNull(opened.NativeIdentity);
            using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // Compare native identity and original bytes on the handle which would receive the write.
                Assert.Equal(opened.NativeIdentity!.File, WindowsMarkdownTarget.RegularIdentity(exclusive.SafeFileHandle));
                var observed = new byte[original.Length];
                exclusive.ReadExactly(observed);
                Assert.Equal(opened.Bytes, observed);
                Assert.Equal(original, observed);
                AssertBlocked(() => File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose());
                AssertBlocked(() => File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose());
                AssertBlocked(() => File.Move(path, displaced));
                AssertBlocked(() => Directory.Move(parent, displacedFolder));
                AssertBlocked(() => Directory.Move(source, displacedRoot));
                Assert.Equal(opened.NativeIdentity.File, WindowsMarkdownTarget.RegularIdentity(exclusive.SafeFileHandle));

                // Isolated fixture only: no concurrent hardlink operation in this positive subcase.
                // The separate counterprobe below proves why this cannot be a product save gate.
                exclusive.Position = 0;
                exclusive.Write(updated);
                exclusive.SetLength(updated.Length);
                exclusive.Flush(flushToDisk: true);
                Assert.Equal(opened.NativeIdentity.File, WindowsMarkdownTarget.RegularIdentity(exclusive.SafeFileHandle));
            }
            Assert.Equal(updated, await File.ReadAllBytesAsync(path));
            Assert.False(File.Exists(displaced));
            Assert.False(Directory.Exists(displacedFolder));
            Assert.False(Directory.Exists(displacedRoot));
            var after = Assert.IsType<MaiksB.Studio.Core.Sources.MarkdownEditByteRead>(
                await scanner.ReadBoundEditAsync(source, new("folder/original.md", updated.Length), default));
            Assert.Equal(updated, after.Bytes);
            Assert.Equal(opened.NativeIdentity!.File, after.NativeIdentity?.File);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task ExclusiveHandleDoesNotPreventHardlinkCreationOnObservedNtfs()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = EditorTestPaths.CreateDirectory("maiksb-ntfs-alias-counterprobe-");
        try
        {
            var source = root.CreateSubdirectory("source").FullName;
            var path = Path.Combine(source, "original.md");
            // Deliberately outside the synthetic source, never outside the temporary fixture.
            var alias = Path.Combine(root.FullName, "alias.md");
            var original = Encoding.UTF8.GetBytes("## unchanged\r\n");
            await File.WriteAllBytesAsync(path, original);
            using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                _ = WindowsMarkdownTarget.RegularIdentity(exclusive.SafeFileHandle);
                // Exact red counterprobe PR #299, workflow 52267496278, job 161635991728:
                // Win32 accepted a new namespace entry despite the exclusive data handle.
                Assert.True(CreateHardLinkW(alias, path, IntPtr.Zero),
                    "Observed NTFS hardlink behavior changed; reassess this capability, do not enable a product write.");
                AssertBlocked(() => File.OpenHandle(alias, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete).Dispose());
                // The observed file is now multi-linked and must be rejected. Never write after this finding.
                Assert.Throws<IOException>(() => WindowsMarkdownTarget.RegularIdentity(exclusive.SafeFileHandle));
                var observed = new byte[original.Length];
                exclusive.ReadExactly(observed);
                Assert.Equal(original, observed);
            }
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
            Assert.Equal(original, await File.ReadAllBytesAsync(alias));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task ExclusiveOpenRejectsAnExistingWritableMappingEvenAfterItsOriginalStreamCloses()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = EditorTestPaths.CreateDirectory("maiksb-ntfs-mapping-");
        try
        {
            var path = Path.Combine(root.FullName, "original.md");
            var original = Encoding.UTF8.GetBytes("## before\n");
            await File.WriteAllBytesAsync(path, original);
            using (var mapped = CreateMapping(path))
            using (var view = mapped.CreateViewAccessor(0, original.Length, MemoryMappedFileAccess.ReadWrite))
            {
                // The creating stream is closed, but the live mapping still grants write access.
                AssertBlocked(() => File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose());
                view.Write(0, (byte)'!');
                view.Flush();
            }
            var externallyChanged = await File.ReadAllBytesAsync(path);
            Assert.Equal((byte)'!', externallyChanged[0]);
            Assert.Equal(original[1..], externallyChanged[1..]);
            using var exclusive = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.False(exclusive.IsInvalid);
        }
        finally { root.Delete(recursive: true); }

        static MemoryMappedFile CreateMapping(string path)
        {
            using var initial = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return MemoryMappedFile.CreateFromFile(initial, null, 0, MemoryMappedFileAccess.ReadWrite,
                HandleInheritability.None, leaveOpen: true);
        }
    }

    private static void AssertBlocked(Action action)
    {
        var error = Record.Exception(action);
        Assert.True(error is IOException or UnauthorizedAccessException, "The competing operation was not rejected by the filesystem.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);
}
