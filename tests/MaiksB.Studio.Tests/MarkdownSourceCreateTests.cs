using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class MarkdownSourceCreateTests
{
    [Theory, Trait("Suite", "Integration")]
    [InlineData("file")]
    [InlineData("folder")]
    [InlineData("existing-file")]
    [InlineData("existing-directory")]
    [InlineData("late-collision")]
    [InlineData("revoked")]
    [InlineData("cancelled")]
    [InlineData("parent-moved")]
    [InlineData("protected")]
    [InlineData("no-intent")]
    [InlineData("symlink-parent")]
    public async Task CreateOneEntryWithoutOverwritingOrCreatingMissingParents(string scenario)
    {
        if (!UnixMarkdownTarget.IsSupported) return;
        var fixture = EditorTestPaths.CreateDirectory("maiksb-source-create-");
        try
        {
            var root = fixture.CreateSubdirectory("source").FullName;
            var parent = Directory.CreateDirectory(Path.Combine(root, "docs")).FullName;
            var destinationPath = scenario == "folder" ? "docs/chapter" :
                scenario == "protected" ? ".git/new.md" : scenario == "symlink-parent" ? "alias/new.md" : "docs/new.md";
            var destination = Path.Combine(root, destinationPath);
            var kind = scenario == "folder" ? MarkdownSourceEntryKind.Directory : MarkdownSourceEntryKind.MarkdownFile;
            if (scenario == "existing-file") await File.WriteAllTextAsync(destination, "existing");
            if (scenario == "existing-directory") Directory.CreateDirectory(destination);
            var outside = fixture.CreateSubdirectory("outside").FullName;
            if (scenario == "symlink-parent") Directory.CreateSymbolicLink(Path.Combine(root, "alias"), outside);
            var identity = WorkspaceId.Create();
            var session = await WorkspaceStore.OpenAsync(fixture.CreateSubdirectory("workspace").FullName, identity);
            await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
            var readOnly = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(identity.Value, default));
            var write = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
                .ChangeAccessModeAsync(identity.Value, readOnly, SourceAccessMode.ReadWrite, default)).Grant);
            using var cancel = new CancellationTokenSource();
            session.SourceCreateReadyOverride = () =>
            {
                if (scenario == "late-collision") File.WriteAllText(destination, "late");
                if (scenario == "revoked") session.DisableGrantAsync(write, default).GetAwaiter().GetResult();
                if (scenario == "cancelled") cancel.Cancel();
                if (scenario == "parent-moved")
                {
                    Directory.Move(parent, Path.Combine(outside, "moved"));
                    Directory.CreateDirectory(parent);
                }
            };
            var result = await new CreateMarkdownSourceEntry().ExecuteAsync(session, session, identity.Value,
                write, destinationPath, kind, scenario != "no-intent", () => true, cancel.Token);
            Assert.Equal(scenario switch
            {
                "file" or "folder" => MarkdownSourceCreateStatus.Created,
                "existing-file" or "existing-directory" or "late-collision" => MarkdownSourceCreateStatus.AlreadyExists,
                "revoked" or "no-intent" => MarkdownSourceCreateStatus.NotAuthorized,
                "cancelled" => MarkdownSourceCreateStatus.Cancelled,
                "protected" => MarkdownSourceCreateStatus.Unsupported,
                _ => MarkdownSourceCreateStatus.Failed
            }, result);
            if (scenario == "file") Assert.Empty(await File.ReadAllBytesAsync(destination));
            else if (scenario == "folder" || scenario == "existing-directory") Assert.Empty(Directory.GetFileSystemEntries(destination));
            else if (scenario is "existing-file" or "late-collision")
                Assert.Equal(scenario == "existing-file" ? "existing" : "late", await File.ReadAllTextAsync(destination));
            else
            {
                Assert.False(File.Exists(destination));
                Assert.False(Directory.Exists(destination));
                Assert.False(File.Exists(Path.Combine(outside, "new.md")));
            }
            if (scenario == "parent-moved") Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(outside, "moved")));
        }
        finally { fixture.Delete(true); }
    }
}
