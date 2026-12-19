using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;
using Xunit;

namespace MaiksB.Studio.Tests;

public sealed class PlainTextSourceTests
{
    [Fact, Trait("Suite", "Integration")]
    public async Task DefaultScannerKeepsExistingMarkdownOnlyScanAndBrowsePolicy()
    {
        using var source = new TestDirectory();
        var sourceRoot = Directory.CreateDirectory(Path.Combine(source.Path, "source")).FullName;
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.md"), "markdown");
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.txt"), "plain text");
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "credentials.txt"), "synthetic secret");

        var scanner = new MarkdownSourceScanner();
        var scan = await scanner.ScanAsync(sourceRoot);
        var list = await scanner.ListAsync(sourceRoot);

        Assert.Equal(ScanStatus.Complete, scan.Status);
        Assert.Equal("note.md", Assert.Single(scan.Documents).RelativePath);
        Assert.Equal(ScanStatus.Complete, list.Status);
        Assert.Equal("note.md", Assert.Single(list.Candidates).RelativePath);

        var workspace = await WorkspaceStore.OpenAsync(Path.Combine(source.Path, "workspace"), WorkspaceId.Create());
        var grant = new SourceGrant(Guid.NewGuid().ToString("N"), sourceRoot, true);
        await ((ISourceGrantStore)workspace).GrantSourceAsync(workspace.Id, grant.SourceId, grant.Root, CancellationToken.None);
        var reconcile = new ReconcileSource(scanner);
        var indexed = await reconcile.ExecuteAsync(workspace, workspace.Id, grant);
        Assert.Equal(SourceReconciliationDisposition.Indexed, indexed.Disposition);
        Assert.Equal("note.md", Assert.Single(indexed.Documents).RelativePath);
        Assert.Single(await workspace.SearchAsync(workspace.Id, "markdown", 10, [grant.SourceId], CancellationToken.None));
        Assert.Empty(await workspace.SearchAsync(workspace.Id, "plain text", 10, [grant.SourceId], CancellationToken.None));

        await File.WriteAllTextAsync(Path.Combine(sourceRoot, "note.txt"), "rebuilt txtmarker");
        var rebuilt = await reconcile.ExecuteAsync(workspace, workspace.Id, grant);
        Assert.Equal(SourceReconciliationDisposition.Indexed, rebuilt.Disposition);
        Assert.Empty(await workspace.SearchAsync(workspace.Id, "txtmarker", 10, [grant.SourceId], CancellationToken.None));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task InternalOptInScannerListsAndOpensLiteralTextThroughTheExistingBrowseGrantBoundary()
    {
        using var source = new TestDirectory();
        const string contents = "**literal syntax** <tag>\n[line](https://example.invalid)";
        await File.WriteAllTextAsync(Path.Combine(source.Path, "note.txt"), contents, new System.Text.UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(source.Path, "credentials.txt"), "synthetic secret");
        await File.WriteAllTextAsync(Path.Combine(source.Path, "page.html"), "not supported");

        var scanner = new MarkdownSourceScanner(null, SourceDocumentFormatSupport.MarkdownAndPlainText);
        var scan = await scanner.ScanAsync(source.Path);
        Assert.Equal(ScanStatus.Complete, scan.Status);
        Assert.Equal("note.txt", Assert.Single(scan.Documents).RelativePath);
        Assert.Equal(contents, scan.Documents[0].Content);

        var grant = new SourceGrant("source-a", source.Path, true);
        var session = new SyntheticGrantReader("workspace-a", grant);
        var browse = new BrowseSourceDocuments(scanner);
        var denied = await browse.ListAsync(session, session.WorkspaceId, grant, Array.Empty<SourceGrant>());
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, denied.Disposition);
        Assert.Empty(denied.Candidates);
        var listing = await browse.ListAsync(session, session.WorkspaceId, grant, [grant]);

        Assert.Equal(BrowseSourceDisposition.Complete, listing.Disposition);
        var candidate = Assert.Single(listing.Candidates);
        Assert.Equal("note.txt", candidate.RelativePath);
        var opened = await browse.OpenAsync(session, session.WorkspaceId, grant, [grant], candidate);
        Assert.Equal(BrowseSourceDisposition.Complete, opened.Disposition);
        Assert.Equal(contents, opened.Document?.Content);
        Assert.Equal("note.txt", opened.OpenedDocumentIdentity?.RelativePath);
        var expectedRevision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(contents))).ToLowerInvariant();
        Assert.Equal(expectedRevision, opened.OpenedDocumentIdentity?.Revision);

        var forged = await browse.OpenAsync(session, session.WorkspaceId, grant, [grant],
            new MarkdownDocumentCandidate("../outside.txt", candidate.Length));
        Assert.Equal(BrowseSourceDisposition.Unavailable, forged.Disposition);
        Assert.Null(forged.Document);
        var cancelled = await browse.OpenAsync(session, session.WorkspaceId, grant, [grant], candidate,
            new CancellationToken(canceled: true));
        Assert.Equal(BrowseSourceDisposition.Cancelled, cancelled.Disposition);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task InternalOptInScannerRetainsStrictUtf8AndExistingSizeLimits()
    {
        using var source = new TestDirectory();
        var invalidRoot = Directory.CreateDirectory(Path.Combine(source.Path, "invalid")).FullName;
        var largeRoot = Directory.CreateDirectory(Path.Combine(source.Path, "large")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(invalidRoot, "invalid.txt"), [0xff, 0xfe]);
        await File.WriteAllBytesAsync(Path.Combine(largeRoot, "large.txt"), [1, 2, 3, 4, 5, 6]);
        var scanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 5),
            SourceDocumentFormatSupport.MarkdownAndPlainText);

        var listing = await scanner.ListAsync(largeRoot);
        var oversizedScan = await scanner.ScanAsync(largeRoot);
        var invalidCandidate = new MarkdownDocumentCandidate("invalid.txt", 2);
        var invalidScan = await scanner.ScanAsync(invalidRoot);

        Assert.Equal(ScanStatus.Incomplete, listing.Status);
        Assert.Equal("file-size-limit", listing.ErrorCode);
        Assert.Equal(ScanStatus.Incomplete, oversizedScan.Status);
        Assert.Empty(oversizedScan.Documents);
        Assert.Equal(ScanStatus.Failed, invalidScan.Status);
        Assert.Null(await scanner.OpenAsync(invalidRoot, invalidCandidate));
    }

    private sealed class SyntheticGrantReader(string workspaceId, SourceGrant grant) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId { get; } = workspaceId;

        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string requestedWorkspaceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<SourceGrant> grants = requestedWorkspaceId == WorkspaceId ? [grant] : Array.Empty<SourceGrant>();
            return Task.FromResult(grants);
        }
    }

    private sealed class TestDirectory : IDisposable
    {
        public string Path { get; }
        public TestDirectory()
        {
            var createdPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(createdPath);
            var fullPath = System.IO.Path.GetFullPath(createdPath);
            var current = System.IO.Path.GetPathRoot(fullPath)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, fullPath)
                         .Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    current = target.FullName;
            }
            Path = current;
        }
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
    }
}
