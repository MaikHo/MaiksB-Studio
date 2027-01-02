using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class MarkdownSourceMoveTests
{
    [Theory, Trait("Suite", "Integration")]
    [InlineData("rename")]
    [InlineData("move")]
    [InlineData("collision")]
    [InlineData("late-collision")]
    [InlineData("changed")]
    [InlineData("revoked")]
    [InlineData("cancelled")]
    [InlineData("parent-moved")]
    [InlineData("protected")]
    [InlineData("no-confirmation")]
    [InlineData("symlink-parent")]
    public async Task MoveExactMarkdownWithoutReplacingAnyDestination(string scenario)
    {
        if (OperatingSystem.IsWindows() || !UnixMarkdownTarget.IsSupported) return;
        var fixture = EditorTestPaths.CreateDirectory("maiksb-source-move-");
        try
        {
            var root = fixture.CreateSubdirectory("source").FullName;
            var parent = Directory.CreateDirectory(Path.Combine(root, "docs")).FullName;
            var source = Path.Combine(root, "old.md");
            var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("# Alt\r\n😀")).ToArray();
            await File.WriteAllBytesAsync(source, bytes);
            File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var outside = fixture.CreateSubdirectory("outside").FullName;
            if (scenario == "symlink-parent") Directory.CreateSymbolicLink(Path.Combine(root, "alias"), outside);
            var destinationPath = scenario switch
            {
                "rename" => "new.md", "protected" => ".git/new.md", "symlink-parent" => "alias/new.md", _ => "docs/new.md"
            };
            var destination = Path.Combine(root, destinationPath);
            if (scenario == "collision") await File.WriteAllTextAsync(destination, "existing");
            var identity = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(fixture.CreateSubdirectory("workspace").FullName, identity);
            await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
            var readOnly = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(identity.Value, default));
            var write = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
                .ChangeAccessModeAsync(identity.Value, readOnly, SourceAccessMode.ReadWrite, default)).Grant);
            var scanner = new MarkdownSourceScanner();
            var browse = new BrowseSourceDocuments(scanner);
            var listed = Assert.Single((await browse.ListAsync(session, identity.Value, write, [write])).Candidates,
                x => x.RelativePath == "old.md");
            var revision = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, identity.Value, write, [write], listed)).OpenedDocumentIdentity);
            var snapshot = Assert.IsType<MarkdownEditSnapshot>((await new OpenMarkdownEditSnapshot(scanner, scanner)
                .ExecuteAsync(session, identity.Value, revision, write, [write], true, () => true)).Snapshot);
            using var cancel = new CancellationTokenSource();
            session.SourceMoveReadyOverride = () =>
            {
                if (scenario == "late-collision") File.WriteAllText(destination, "late");
                if (scenario == "changed") File.WriteAllText(source, "external");
                if (scenario == "revoked") session.DisableGrantAsync(write, default).GetAwaiter().GetResult();
                if (scenario == "cancelled") cancel.Cancel();
                if (scenario == "parent-moved")
                {
                    Directory.Move(parent, Path.Combine(outside, "moved"));
                    Directory.CreateDirectory(parent);
                }
            };
            var result = await new MoveMarkdownSourceFile().ExecuteAsync(session, session, snapshot, destinationPath,
                scenario != "no-confirmation", () => true, cancel.Token);
            Assert.Equal(scenario switch
            {
                "rename" or "move" => MarkdownSourceMoveStatus.Moved,
                "collision" or "late-collision" => MarkdownSourceMoveStatus.AlreadyExists,
                "revoked" or "no-confirmation" => MarkdownSourceMoveStatus.NotAuthorized,
                "cancelled" => MarkdownSourceMoveStatus.Cancelled,
                "protected" => MarkdownSourceMoveStatus.Unsupported,
                _ => MarkdownSourceMoveStatus.Conflict
            }, result);
            if (result == MarkdownSourceMoveStatus.Moved)
            {
                Assert.False(File.Exists(source));
                Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
                using var visible = UnixMarkdownTarget.Open(root, destinationPath);
                Assert.Equal(snapshot.NativeIdentity!.File, visible.Identity.File);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(destination));
            }
            else
            {
                Assert.Equal(scenario == "changed" ? Encoding.UTF8.GetBytes("external") : bytes, await File.ReadAllBytesAsync(source));
                if (scenario is "collision" or "late-collision")
                    Assert.Equal(scenario == "collision" ? "existing" : "late", await File.ReadAllTextAsync(destination));
                else Assert.False(File.Exists(destination));
                Assert.False(File.Exists(Path.Combine(outside, "new.md")));
            }
            if (scenario == "parent-moved") Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(outside, "moved")));
        }
        finally { fixture.Delete(true); }
    }
}
