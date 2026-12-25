using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class MarkdownEditSnapshotTests
{
    [Theory, Trait("Suite", "Integration")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditOpenRechecksGrantAndExactBytesWithoutChangingFile(bool bom)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var path = Path.Combine(root, "note.md");
        const string text = "## Größe\r\n**fett**\n:::unknown\r\n[Link](../a.md)\n😀 e\u0301\t";
        var bytes = (bom ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>()).Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        // Encoding.UTF8.GetPreamble normally returns EF BB BF; deliberately test exact bytes rather than writer defaults.
        if (bom) Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        await File.WriteAllBytesAsync(path, bytes);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var listed = Assert.Single((await browse.ListAsync(session, id.Value, ro, [ro])).Candidates);
        var opened = await browse.OpenAsync(session, id.Value, ro, [ro], listed);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        var edit = new OpenMarkdownEditSnapshot(scanner, scanner);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, ro, [ro], true, () => true)).Disposition);
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], false, () => true)).Disposition);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw, rw], true, () => true)).Disposition);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => false)).Disposition);
        var snapshot = Assert.IsType<MarkdownEditSnapshot>((await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Snapshot);
        Assert.Equal(text, snapshot.Content);
        Assert.Equal(bom, snapshot.HasUtf8Bom);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), snapshot.ByteRevision);
        Assert.Equal(identity, snapshot.Identity);
        Assert.Equal(rw, snapshot.Grant);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        // A same-length external edit must not be presented as the previously opened revision.
        var changed = bytes.ToArray(); changed[bom ? 3 : 0] = (byte)'!';
        await File.WriteAllBytesAsync(path, changed);
        var conflict = await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true);
        Assert.Equal(MarkdownEditOpenDisposition.Conflict, conflict.Disposition);
        Assert.Null(conflict.Snapshot);
        Assert.Equal(changed, await File.ReadAllBytesAsync(path));
        await session.DisableGrantAsync(rw, default);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Disposition);
    }

    [Theory, Trait("Suite", "Unit")]
    [InlineData(".git/tracked.md", false)]
    [InlineData(".SSH/key.md", false)]
    [InlineData("nested/secrets.md", false)]
    [InlineData(".env.test.md", false)]
    [InlineData("../note.md", false)]
    [InlineData("note.txt", false)]
    [InlineData("nested/CON.md", false)]
    [InlineData("nested/guide.md", true)]
    [InlineData("Über sicht.MARKDOWN", true)]
    public void EditorPathPolicyRejectsProtectedNamesBeforeInfrastructure(string path, bool allowed) =>
        Assert.Equal(allowed, MarkdownEditPathPolicy.IsAllowed(path));

    [Fact, Trait("Suite", "Integration")]
    public async Task ProtectedPathsRemainExcludedAfterExplicitReadWriteGrantAndAtDirectByteBoundary()
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        Directory.CreateDirectory(Path.Combine(root, ".ssh"));
        var forbidden = new[] { ".git/tracked.md", ".ssh/key.md", "secrets.md", ".env.test.md", "a.txt" };
        foreach (var name in forbidden)
            await File.WriteAllTextAsync(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)), "synthetic");
        await File.WriteAllTextAsync(Path.Combine(root, "safe.md"), "# safe");
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var listed = await new BrowseSourceDocuments(scanner).ListAsync(session, id.Value, rw, [rw]);
        Assert.Equal("safe.md", Assert.Single(listed.Candidates).RelativePath);
        foreach (var name in forbidden)
        {
            Assert.Null(await scanner.ReadEditBytesAsync(root, new MarkdownDocumentCandidate(name, 9), default));
            // The existing direct read path also rejects protected candidates; TXT is outside this scanner's format scope.
            Assert.Null(await scanner.OpenAsync(root, new MarkdownDocumentCandidate(name, 9)));
            Assert.Equal("synthetic", await File.ReadAllTextAsync(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar))));
        }
        Assert.Null(await scanner.ReadEditBytesAsync(root, new MarkdownDocumentCandidate("../safe.md", 6), default));
        Assert.Null(await scanner.ReadEditBytesAsync(Path.Combine(root, ".git"), new MarkdownDocumentCandidate("tracked.md", 9), default));
        Assert.Equal("# safe", await File.ReadAllTextAsync(Path.Combine(root, "safe.md")));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task RevocationDuringByteReadDiscardsContentAndNeverReturnsSnapshot()
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        const string text = "# safe";
        await File.WriteAllTextAsync(Path.Combine(root, "safe.md"), text);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var candidate = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, rw, [rw], candidate)).OpenedDocumentIdentity);
        var gated = new BlockingReader(scanner);
        var task = new OpenMarkdownEditSnapshot(scanner, gated).ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true);
        await gated.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.DisableGrantAsync(rw, default);
        gated.Release.TrySetResult();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized, result.Disposition);
        Assert.Null(result.Snapshot);
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(root, "safe.md")));
    }

    private sealed class BlockingReader(IMarkdownEditSnapshotReader inner) : IMarkdownEditSnapshotReader
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<byte[]?> ReadEditBytesAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken token)
        {
            var bytes = await inner.ReadEditBytesAsync(root, candidate, token);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(token);
            return bytes;
        }
    }
    private sealed class TestDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = EditorTestPaths.CreateDirectory("maiksb-edit-snapshot-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

}

internal static class EditorTestPaths
{
    public static DirectoryInfo CreateDirectory(string prefix)
    {
        var created = Directory.CreateTempSubdirectory(prefix).FullName;
        var current = Path.GetPathRoot(created)!;
        foreach (var part in Path.GetRelativePath(current, created).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true) is { } target)
                current = target.FullName;
        }
        return new DirectoryInfo(current);
    }
}
