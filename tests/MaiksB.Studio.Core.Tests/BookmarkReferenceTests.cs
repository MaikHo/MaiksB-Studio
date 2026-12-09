using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class BookmarkReferenceTests
{
    private const string Workspace = "06d399c14218478495b9a21c4a8a87c0";
    private const string Root = "/synthetic/workspace/source";
    private const string SourceId = "synthetic-source-id";
    private const string RelativePath = "notes/topic.md";
    private const string Content = "synthetic opened document";

    [Fact]
    public async Task CapturesOnlyWorkspaceSourceRelativePathAndOpenedRevision()
    {
        var hit = Hit();
        var opened = await Open(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root));

        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        Assert.True(BookmarkReference.TryCapture(hit, opened, out var reference));
        Assert.NotNull(reference);
        Assert.Equal(WorkspaceId.Parse(Workspace), reference.WorkspaceId);
        Assert.Equal(SourceId, reference.SourceId);
        Assert.Equal(RelativePath, reference.RelativePath);
        Assert.Equal(DocumentRevision.Compute(Content), reference.Revision);
        var propertyNames = typeof(BookmarkReference).GetProperties()
            .Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(nameof(MarkdownDocument.Content), propertyNames);
        Assert.DoesNotContain(nameof(SearchHit.Snippet), propertyNames);
        Assert.DoesNotContain("Root", propertyNames);

        var mismatchedGrant = opened with { Grant = new("other-source", Root, true) };
        Assert.False(BookmarkReference.TryCapture(hit, mismatchedGrant, out var mismatchedReference));
        Assert.Null(mismatchedReference);
    }

    [Fact]
    public async Task ChangedOrIncompleteDocumentCannotBeCaptured()
    {
        var hit = Hit();
        var changed = await Open(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, "different synthetic content")], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Stale, changed.Disposition);
        Assert.False(BookmarkReference.TryCapture(hit, changed, out var changedReference));
        Assert.Null(changedReference);

        var incomplete = await Open(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Incomplete, [new(RelativePath, Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Unavailable, incomplete.Disposition);
        Assert.False(BookmarkReference.TryCapture(hit, incomplete, out var incompleteReference));
        Assert.Null(incompleteReference);
    }

    [Fact]
    public async Task RevokedOrForeignWorkspaceGrantCannotBeCaptured()
    {
        var hit = Hit();
        var revoked = await Open(hit, [new(SourceId, Root, false)],
            new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, revoked.Disposition);
        Assert.False(BookmarkReference.TryCapture(hit, revoked, out var revokedReference));
        Assert.Null(revokedReference);

        var foreignWorkspace = await new OpenSearchHit(new SyntheticScanner(
                new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root)))
            .ExecuteAsync(new SyntheticGrantReader("foreign-workspace", [new(SourceId, Root, true)]), Workspace,
                hit, [new(SourceId, Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, foreignWorkspace.Disposition);
        Assert.False(BookmarkReference.TryCapture(hit, foreignWorkspace, out var foreignReference));
        Assert.Null(foreignReference);

        const string OtherWorkspace = "93473074df4e4ef095504e6df369c911";
        var otherHit = hit with { WorkspaceId = OtherWorkspace };
        var openedElsewhere = await new OpenSearchHit(new SyntheticScanner(
                new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root)))
            .ExecuteAsync(new SyntheticGrantReader(OtherWorkspace, [new(SourceId, Root, true)]), OtherWorkspace,
                otherHit, [new(SourceId, Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.Opened, openedElsewhere.Disposition);
        Assert.False(BookmarkReference.TryCapture(hit, openedElsewhere, out var mismatchedWorkspaceReference));
        Assert.Null(mismatchedWorkspaceReference);
    }

    [Theory]
    [InlineData("/absolute/path.md")]
    [InlineData("../outside.md")]
    [InlineData("C:/absolute/path.md")]
    [InlineData("notes\\topic.md")]
    [InlineData("notes//topic.md")]
    public async Task NonCanonicalOrRootedPathCannotBeCaptured(string relativePath)
    {
        var hit = Hit(relativePath);
        var opened = await Open(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new(relativePath, Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        Assert.False(BookmarkReference.TryCapture(hit, opened, out var reference));
        Assert.Null(reference);
    }

    private static SearchHit Hit(string relativePath = RelativePath) =>
        new(Workspace, SourceId, relativePath, DocumentRevision.Compute(Content), "synthetic snippet");

    private static Task<OpenSearchHitResult> Open(SearchHit hit, IReadOnlyList<SourceGrant> grants,
        MarkdownScanResult scan) => new OpenSearchHit(new SyntheticScanner(scan)).ExecuteAsync(
        new SyntheticGrantReader(Workspace, grants), Workspace, hit, grants);

    private sealed class SyntheticScanner(MarkdownScanResult result) : IMarkdownSourceScanner
    {
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null) => Task.FromResult(result);
    }

    private sealed class SyntheticGrantReader(string workspaceId, IReadOnlyList<SourceGrant> grants)
        : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId { get; } = workspaceId;

        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SourceGrant>>(
                string.Equals(workspaceId, WorkspaceId, StringComparison.Ordinal) ? grants : []);
    }
}
