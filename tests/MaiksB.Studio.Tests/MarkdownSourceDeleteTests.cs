using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class MarkdownSourceDeleteTests
{
    [Theory, Trait("Suite", "Integration")]
    [InlineData("removed")]
    [InlineData("changed-before")]
    [InlineData("changed-after")]
    [InlineData("revoked")]
    [InlineData("cancelled")]
    [InlineData("no-confirmation")]
    [InlineData("read-only")]
    [InlineData("parent-moved")]
    public async Task SingleFileRemovalRetainsActualObjectAndNeverRecursivelyDeletes(string scenario)
    {
        if (OperatingSystem.IsWindows() || !UnixMarkdownTarget.IsSupported) return;
        var fixture = EditorTestPaths.CreateDirectory("maiksb-source-remove-");
        try
        {
            var root = fixture.CreateSubdirectory("source").FullName;
            var parent = Directory.CreateDirectory(Path.Combine(root, "docs")).FullName;
            var path = Path.Combine(parent, "note.md");
            var neighbor = Path.Combine(parent, "neighbor.txt");
            await File.WriteAllTextAsync(neighbor, "keep");
            var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("# Alt\r\n😀")).ToArray();
            await File.WriteAllBytesAsync(path, bytes);
            File.SetUnixFileMode(path, scenario == "read-only" ? UnixFileMode.UserRead : UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var managed = fixture.CreateSubdirectory("workspace").FullName;
            var outside = fixture.CreateSubdirectory("outside").FullName;
            var id = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(managed, id);
            await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
            var readOnly = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
            var write = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
                .ChangeAccessModeAsync(id.Value, readOnly, SourceAccessMode.ReadWrite, default)).Grant);
            var scanner = new MarkdownSourceScanner();
            var browse = new BrowseSourceDocuments(scanner);
            var listed = Assert.Single((await browse.ListAsync(session, id.Value, write, [write])).Candidates);
            var revision = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, write, [write], listed)).OpenedDocumentIdentity);
            var snapshot = Assert.IsType<MarkdownEditSnapshot>((await new OpenMarkdownEditSnapshot(scanner, scanner)
                .ExecuteAsync(session, id.Value, revision, write, [write], true, () => true)).Snapshot);
            using var cancel = new CancellationTokenSource();
            var external = Encoding.UTF8.GetBytes("external");
            session.SourceDeleteReadyOverride = () =>
            {
                if (scenario == "changed-before") File.WriteAllBytes(path, external);
                if (scenario == "revoked") session.DisableGrantAsync(write, default).GetAwaiter().GetResult();
                if (scenario == "cancelled") cancel.Cancel();
                if (scenario == "parent-moved")
                {
                    Directory.Move(parent, Path.Combine(outside, "moved"));
                    Directory.CreateDirectory(parent);
                }
            };
            session.SourceDeleteBeforeMoveOverride = () =>
            {
                if (scenario == "changed-after") File.WriteAllBytes(path, external);
            };
            var result = await new DeleteMarkdownSourceFile().ExecuteAsync(session, session, snapshot,
                scenario != "no-confirmation", () => true, cancel.Token);
            Assert.Equal(scenario switch
            {
                "removed" => MarkdownSourceDeleteStatus.Removed,
                "changed-after" => MarkdownSourceDeleteStatus.OutcomeUnknown,
                "changed-before" or "parent-moved" => MarkdownSourceDeleteStatus.Conflict,
                "revoked" or "no-confirmation" => MarkdownSourceDeleteStatus.NotAuthorized,
                "read-only" => MarkdownSourceDeleteStatus.Unsupported,
                _ => MarkdownSourceDeleteStatus.Cancelled
            }, result.Status);
            if (scenario is "removed" or "changed-after")
            {
                Assert.False(File.Exists(path));
                Assert.NotNull(result.RecoveryEntry);
                var retained = Path.Combine(managed, result.RecoveryEntry);
                Assert.Equal(scenario == "removed" ? bytes : external, await File.ReadAllBytesAsync(retained));
                using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(retained)!, "intent.json")));
                Assert.Equal(snapshot.ByteRevision, manifest.RootElement.GetProperty("ExpectedByteRevision").GetString());
                Assert.Equal("docs/note.md", manifest.RootElement.GetProperty("RelativePath").GetString());
                Assert.Equal("intent-only", manifest.RootElement.GetProperty("State").GetString());
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(Path.GetDirectoryName(retained)!, "intent.json")));
            }
            else
            {
                Assert.Null(result.RecoveryEntry);
                var visible = scenario == "parent-moved" ? Path.Combine(outside, "moved", "note.md") : path;
                Assert.Equal(scenario == "changed-before" ? external : bytes, await File.ReadAllBytesAsync(visible));
                Assert.Empty(Directory.GetFiles(managed, "original.bin", SearchOption.AllDirectories));
            }
            Assert.Equal("keep", await File.ReadAllTextAsync(scenario == "parent-moved" ? Path.Combine(outside, "moved", "neighbor.txt") : neighbor));
        }
        finally { fixture.Delete(true); }
    }
}
