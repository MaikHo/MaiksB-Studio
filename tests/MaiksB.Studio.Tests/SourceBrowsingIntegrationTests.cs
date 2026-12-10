using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class SourceBrowsingIntegrationTests
{
    [Fact, Trait("Suite", "Integration")]
    public async Task ListingIsMetadataOnlyBoundedAndOpeningReadsOnlyTheChosenCandidate()
    {
        using var root = new TemporaryDirectory();
        using var outside = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(root.Path, "one.md"), "one", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(root.Path, "two.md"), "two", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(root.Path, "three.md"), "three", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(root.Path, "ignored.txt"), "ignored", cancellationToken: TestContext.Current.CancellationToken);
        var linkedPath = Path.Combine(root.Path, "linked.md");
        var externalFile = Path.Combine(outside.Path, "external.md");
        await File.WriteAllTextAsync(externalFile, "outside", cancellationToken: TestContext.Current.CancellationToken);
        File.CreateSymbolicLink(linkedPath, externalFile);
        var scanner = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFiles: 2));

        var listing = await scanner.ListAsync(root.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ScanStatus.Incomplete, listing.Status);
        Assert.Equal("file-count-limit", listing.ErrorCode);
        Assert.Equal(2, listing.Candidates.Count);
        Assert.DoesNotContain(listing.Candidates, item => item.RelativePath == "linked.md");
        Assert.All(listing.Candidates, item => Assert.True(Path.IsPathFullyQualified(item.RelativePath) is false));
        Assert.All(listing.Candidates, item => Assert.InRange(item.Length, 0, 5));

        var selected = listing.Candidates[0];
        var expectedContent = await File.ReadAllTextAsync(Path.Combine(root.Path, selected.RelativePath), cancellationToken: TestContext.Current.CancellationToken);
        var opened = await scanner.OpenAsync(root.Path, selected, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(opened);
        Assert.Equal(selected.RelativePath, opened.RelativePath);
        Assert.Equal(expectedContent, opened.Content);
        Assert.Null(await scanner.OpenAsync(root.Path, new MarkdownDocumentCandidate("../outside.md", 0), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await scanner.OpenAsync(root.Path, new MarkdownDocumentCandidate("%2e%2e/outside.md", 0), cancellationToken: TestContext.Current.CancellationToken));

        await File.WriteAllTextAsync(Path.Combine(root.Path, "large.md"), "more than five bytes", cancellationToken: TestContext.Current.CancellationToken);
        var byteBounded = new MarkdownSourceScanner(new MarkdownScanLimits(MaxFileBytes: 5));
        var byteListing = await byteBounded.ListAsync(root.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ScanStatus.Incomplete, byteListing.Status);
        Assert.DoesNotContain(byteListing.Candidates, item => item.RelativePath == "large.md");
        Assert.Null(await byteBounded.OpenAsync(root.Path, new MarkdownDocumentCandidate("large.md", 20), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task SameRelativeNameStaysBoundToTheSelectedSourceAndWorkspaceWithoutIndexWrites()
    {
        using var root = new TemporaryDirectory();
        var workspaceAPath = Path.Combine(root.Path, "workspace-a");
        var workspaceBPath = Path.Combine(root.Path, "workspace-b");
        var sourceAPath = Path.Combine(root.Path, "source-a");
        var sourceBPath = Path.Combine(root.Path, "source-b");
        var sourceCPath = Path.Combine(root.Path, "source-c");
        Directory.CreateDirectory(sourceAPath);
        Directory.CreateDirectory(sourceBPath);
        Directory.CreateDirectory(sourceCPath);
        await File.WriteAllTextAsync(Path.Combine(sourceAPath, "same.md"), "workspace A source A", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(sourceBPath, "same.md"), "workspace A source B", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(sourceCPath, "same.md"), "workspace B source C", cancellationToken: TestContext.Current.CancellationToken);

        var storeA = await WorkspaceStore.OpenAsync(workspaceAPath, WorkspaceId.Create(), cancellationToken: TestContext.Current.CancellationToken);
        var storeB = await WorkspaceStore.OpenAsync(workspaceBPath, WorkspaceId.Create(), cancellationToken: TestContext.Current.CancellationToken);
        var grantA = new SourceGrant(WorkspaceId.Create().Value, sourceAPath, true);
        var grantB = new SourceGrant(WorkspaceId.Create().Value, sourceBPath, true);
        var grantC = new SourceGrant(WorkspaceId.Create().Value, sourceCPath, true);
        await ((ISourceGrantStore)storeA).GrantSourceAsync(storeA.Id, grantA.SourceId, grantA.Root, CancellationToken.None);
        await ((ISourceGrantStore)storeA).GrantSourceAsync(storeA.Id, grantB.SourceId, grantB.Root, CancellationToken.None);
        await ((ISourceGrantStore)storeB).GrantSourceAsync(storeB.Id, grantC.SourceId, grantC.Root, CancellationToken.None);
        var useCase = new BrowseSourceDocuments(new MarkdownSourceScanner());

        var docA = await Open(storeA, grantA, [grantA, grantB], useCase);
        var docB = await Open(storeA, grantB, [grantA, grantB], useCase);
        var docC = await Open(storeB, grantC, [grantC], useCase);

        Assert.Equal("same.md", docA.RelativePath);
        Assert.Equal("workspace A source A", docA.Content);
        Assert.Equal("workspace A source B", docB.Content);
        Assert.Equal("workspace B source C", docC.Content);
        Assert.Empty(await storeA.GetIndexedSourceIdsAsync(storeA.Id, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(await storeB.GetIndexedSourceIdsAsync(storeB.Id, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, (await ((ISourceGrantStore)storeA).GetSourceGrantsAsync(storeA.Id, CancellationToken.None)).Count);
        Assert.Single(await ((ISourceGrantStore)storeB).GetSourceGrantsAsync(storeB.Id, CancellationToken.None));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task RelativeNavigationUsesListedCandidatesAndPersistedWorkspaceGrant()
    {
        using var root = new TemporaryDirectory();
        var workspacePath = Path.Combine(root.Path, "workspace");
        var sourcePath = Path.Combine(root.Path, "source");
        Directory.CreateDirectory(Path.Combine(sourcePath, "docs"));
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "docs", "index.md"), "[guide](../guide.md)", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "docs", "guide.md"), "nested guide", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(sourcePath, "guide.md"), "root guide", cancellationToken: TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows())
            await File.WriteAllTextAsync(Path.Combine(sourcePath, "docs\\index.md"), "literal backslash filename", cancellationToken: TestContext.Current.CancellationToken);

        var store = await WorkspaceStore.OpenAsync(workspacePath, WorkspaceId.Create(), cancellationToken: TestContext.Current.CancellationToken);
        var grant = new SourceGrant(WorkspaceId.Create().Value, sourcePath, true);
        await ((ISourceGrantStore)store).GrantSourceAsync(store.Id, grant.SourceId, grant.Root, CancellationToken.None);
        var useCase = new BrowseSourceDocuments(new MarkdownSourceScanner());
        var listing = await useCase.ListAsync(store, store.Id, grant, [grant], cancellationToken: TestContext.Current.CancellationToken);
        var originCandidate = Assert.Single(listing.Candidates, candidate => candidate.RelativePath == "docs/index.md");
        var nestedCandidate = Assert.Single(listing.Candidates, candidate => candidate.RelativePath == "docs/guide.md");
        Assert.DoesNotContain(listing.Candidates, candidate => candidate.RelativePath.Contains('\\'));
        var nested = await useCase.OpenAsync(store, store.Id, grant, [grant], nestedCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Complete, nested.Disposition);
        Assert.Equal("docs/guide.md", nested.Document?.RelativePath);
        Assert.Equal("nested guide", nested.Document?.Content);
        var relativeTarget = BrowseSourceDocuments.ResolveRelativeTarget(originCandidate.RelativePath, "../guide.md", listing.Candidates);
        var rootCandidate = Assert.Single(listing.Candidates, candidate => candidate.RelativePath == "guide.md");
        Assert.Same(rootCandidate, relativeTarget);

        var navigated = await useCase.OpenAsync(store, store.Id, grant, [grant], rootCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Complete, navigated.Disposition);
        Assert.Equal("root guide", navigated.Document?.Content);
        var returned = await useCase.OpenAsync(store, store.Id, grant, [grant], originCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Complete, returned.Disposition);
        Assert.Equal("[guide](../guide.md)", returned.Document?.Content);
        Assert.Empty(await store.GetIndexedSourceIdsAsync(store.Id, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(grant, Assert.Single(await ((ISourceGrantStore)store).GetSourceGrantsAsync(store.Id, CancellationToken.None)));

        File.Delete(Path.Combine(sourcePath, "guide.md"));
        var missing = await useCase.OpenAsync(store, store.Id, grant, [grant], rootCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Unavailable, missing.Disposition);
        Assert.Equal("candidate-unavailable", missing.ErrorCode);
        Assert.Null(missing.Document);

        await store.DisableSourceAsync(grant.SourceId, CancellationToken.None);
        var revoked = await useCase.OpenAsync(store, store.Id, grant, [grant], originCandidate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, revoked.Disposition);
        Assert.Null(revoked.Document);
    }

    private static async Task<MarkdownDocument> Open(IWorkspaceSession session, SourceGrant selected,
        IReadOnlyList<SourceGrant> scope, BrowseSourceDocuments useCase)
    {
        var list = await useCase.ListAsync(session, session.Id, selected, scope);
        Assert.Equal(BrowseSourceDisposition.Complete, list.Disposition);
        return Assert.IsType<MarkdownDocument>((await useCase.OpenAsync(session, session.Id, selected, scope,
            Assert.Single(list.Candidates))).Document);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; }
        public TemporaryDirectory()
        {
            var raw = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(raw);
            Path = ResolveAliases(raw);
        }
        public void Dispose() => Directory.Delete(Path, recursive: true);

        private static string ResolveAliases(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var current = System.IO.Path.GetPathRoot(full)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, full)
                         .Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target) current = target.FullName;
            }
            return current;
        }
    }
}
