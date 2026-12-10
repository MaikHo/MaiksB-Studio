using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class BookmarkReferenceTests
{
    private const string Workspace = "06d399c14218478495b9a21c4a8a87c0";
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bookmark-synthetic-source"));
    private const string SourceId = "7d507fa84f9040d8a189985ce850c9bd";
    private const string RelativePath = "notes/topic.md";
    private const string Content = "synthetic opened document";

    [Fact]
    public async Task SearchOpenEmitsOnlyWorkspaceSourcePathAndActuallyOpenedRevision()
    {
        var hit = Hit();
        var opened = await OpenSearch(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root));

        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        Assert.NotNull(opened.OpenedDocumentIdentity);
        Assert.True(BookmarkReference.TryCapture(opened.OpenedDocumentIdentity, out var reference));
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
        Assert.DoesNotContain(nameof(OpenedSourceDocumentIdentity), propertyNames);
    }

    [Fact]
    public async Task BrowseOpenEmitsSameReferenceWithoutAnotherListOrRead()
    {
        const string reservedCharactersPath = "notes/topic #2?x=1%.md";
        var candidate = new MarkdownDocumentCandidate(reservedCharactersPath, Content.Length);
        var browser = new SyntheticBrowser(Root, [candidate], Content);
        var grant = new SourceGrant(SourceId, Root, true);
        var result = await new BrowseSourceDocuments(browser).OpenAsync(
            new SyntheticGrantReader(Workspace, [grant]), Workspace, grant, [grant], candidate, TestContext.Current.CancellationToken);

        Assert.Equal(BrowseSourceDisposition.Complete, result.Disposition);
        Assert.NotNull(result.OpenedDocumentIdentity);
        Assert.Equal(reservedCharactersPath, result.OpenedDocumentIdentity.RelativePath);
        Assert.Equal(DocumentRevision.Compute(Content), result.OpenedDocumentIdentity.Revision);
        Assert.Equal(1, browser.ListCalls);
        Assert.Equal(1, browser.OpenCalls);

        Assert.True(BookmarkReference.TryCapture(result.OpenedDocumentIdentity, out var reference));
        Assert.NotNull(reference);
        Assert.Equal(WorkspaceId.Parse(Workspace), reference.WorkspaceId);
        Assert.Equal(SourceId, reference.SourceId);
        Assert.Equal(reservedCharactersPath, reference.RelativePath);
        Assert.Equal(DocumentRevision.Compute(Content), reference.Revision);
        Assert.Equal(1, browser.ListCalls);
        Assert.Equal(1, browser.OpenCalls);

        // Identity paths are not Markdown link syntax: link parsing keeps its own stricter rules.
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget(
            "notes/index.md", "topic #2?x=1%.md", [candidate]));
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public async Task BookmarkReopenRequiresCurrentUniquePathGrantAndExactRevision()
    {
        var workspace = WorkspaceId.Parse(Workspace);
        var grant = new SourceGrant(SourceId, Root, true);
        var reference = AssertBookmark(Content);
        var candidate = new MarkdownDocumentCandidate(RelativePath, Content.Length);

        var opened = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [candidate], Content)))
            .ExecuteAsync(new SyntheticGrantReader(Workspace, [grant]), Workspace, reference, [grant], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.Opened, opened.Status);
        Assert.Equal(Content, opened.Document?.Content);

        var changed = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [candidate], "changed synthetic document")))
            .ExecuteAsync(new SyntheticGrantReader(Workspace, [grant]), Workspace, reference, [grant], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.Changed, changed.Status);
        Assert.Null(changed.Document);

        var missing = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [], Content)))
            .ExecuteAsync(new SyntheticGrantReader(Workspace, [grant]), Workspace, reference, [grant], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.Missing, missing.Status);
        Assert.Null(missing.Document);

        var ambiguous = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [candidate, candidate], Content)))
            .ExecuteAsync(new SyntheticGrantReader(Workspace, [grant]), Workspace, reference, [grant], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.Ambiguous, ambiguous.Status);
        Assert.Null(ambiguous.Document);

        var revoked = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [candidate], Content)))
            .ExecuteAsync(new SyntheticGrantReader(Workspace, [grant with { IsEnabled = false }]),
                Workspace, reference, [grant], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.Revoked, revoked.Status);
        Assert.Null(revoked.Document);

        var foreignWorkspace = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [candidate], Content)))
            .ExecuteAsync(new SyntheticGrantReader("different-workspace", [grant]), Workspace, reference, [grant], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.WorkspaceMismatch, foreignWorkspace.Status);
        Assert.Null(foreignWorkspace.Document);

        var conflictingScope = await new OpenBookmark(new BrowseSourceDocuments(
                new SyntheticBrowser(Root, [candidate], Content)))
            .ExecuteAsync(new SyntheticGrantReader(Workspace, [grant]), Workspace, reference,
                [grant, grant with { Root = Root + "-other" }], TestContext.Current.CancellationToken);
        Assert.Equal(OpenBookmarkStatus.Ambiguous, conflictingScope.Status);
        Assert.Null(conflictingScope.Document);

        BookmarkReference AssertBookmark(string content)
        {
            Assert.True(BookmarkReference.TryCreate(workspace, SourceId, RelativePath,
                DocumentRevision.Compute(content), out var bookmark));
            return bookmark!;
        }
    }

    [Fact]
    public async Task RejectedOrAmbiguousSearchOpenEmitsNoReferenceSignal()
    {
        var hit = Hit();
        var revoked = await OpenSearch(hit, [new(SourceId, Root, false)],
            new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, revoked.Disposition);
        Assert.Null(revoked.OpenedDocumentIdentity);

        var missing = await OpenSearch(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new("other.md", Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Stale, missing.Disposition);
        Assert.Null(missing.OpenedDocumentIdentity);

        var ambiguous = await OpenSearch(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete,
                [new(RelativePath, Content), new(RelativePath, Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Stale, ambiguous.Disposition);
        Assert.Null(ambiguous.OpenedDocumentIdentity);

        var invalidPath = await OpenSearch(Hit("../outside.md"), [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new("../outside.md", Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, invalidPath.Disposition);
        Assert.Null(invalidPath.OpenedDocumentIdentity);
    }

    [Fact]
    public async Task SearchOpenPreservesNativeLegacyPathWithoutReinterpretingUnixBackslashNames()
    {
        const string nativePath = @"nested\topic.md";
        var hit = Hit(nativePath);
        var opened = await OpenSearch(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new(nativePath, Content)], SourcePath: Root));

        Assert.Equal(OpenSearchHitDisposition.Opened, opened.Disposition);
        Assert.Equal(OperatingSystem.IsWindows() ? "nested/topic.md" : nativePath,
            opened.OpenedDocumentIdentity?.RelativePath);
        Assert.Equal(nativePath, opened.Document?.RelativePath);
    }

    [Fact]
    public async Task RejectedOrAmbiguousBrowseOpenEmitsNoReferenceSignal()
    {
        var candidate = new MarkdownDocumentCandidate(RelativePath, Content.Length);
        var grant = new SourceGrant(SourceId, Root, true);
        var session = new SyntheticGrantReader(Workspace, [grant]);

        var missingBrowser = new SyntheticBrowser(Root, [], Content);
        var missing = await new BrowseSourceDocuments(missingBrowser).OpenAsync(
            session, Workspace, grant, [grant], candidate, TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Unavailable, missing.Disposition);
        Assert.Null(missing.OpenedDocumentIdentity);
        Assert.Equal(0, missingBrowser.OpenCalls);

        var ambiguousBrowser = new SyntheticBrowser(Root, [candidate, candidate], Content);
        var ambiguous = await new BrowseSourceDocuments(ambiguousBrowser).OpenAsync(
            session, Workspace, grant, [grant], candidate, TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Unavailable, ambiguous.Disposition);
        Assert.Equal("candidate-ambiguous", ambiguous.ErrorCode);
        Assert.Null(ambiguous.OpenedDocumentIdentity);
        Assert.Equal(0, ambiguousBrowser.OpenCalls);

        var conflictingMetadataBrowser = new SyntheticBrowser(
            Root, [candidate, candidate with { Length = candidate.Length + 1 }], Content);
        var conflictingMetadata = await new BrowseSourceDocuments(conflictingMetadataBrowser).OpenAsync(
            session, Workspace, grant, [grant], candidate, TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Unavailable, conflictingMetadata.Disposition);
        Assert.Equal("candidate-ambiguous", conflictingMetadata.ErrorCode);
        Assert.Null(conflictingMetadata.OpenedDocumentIdentity);
        Assert.Equal(0, conflictingMetadataBrowser.OpenCalls);

        var invalidPathBrowser = new SyntheticBrowser(Root, [candidate], Content);
        var invalidPath = await new BrowseSourceDocuments(invalidPathBrowser).OpenAsync(
            session, Workspace, grant, [grant], new("../outside.md", Content.Length), TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.Unavailable, invalidPath.Disposition);
        Assert.Null(invalidPath.OpenedDocumentIdentity);
        Assert.Equal(0, invalidPathBrowser.OpenCalls);
    }

    [Fact]
    public async Task ChangedIncompleteRevokedAndForeignWorkspaceResultsHaveNoSignal()
    {
        var hit = Hit();
        var changed = await OpenSearch(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, "different synthetic content")], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Stale, changed.Disposition);
        Assert.Null(changed.OpenedDocumentIdentity);

        var incomplete = await OpenSearch(hit, [new(SourceId, Root, true)],
            new MarkdownScanResult(ScanStatus.Incomplete, [new(RelativePath, Content)], SourcePath: Root));
        Assert.Equal(OpenSearchHitDisposition.Unavailable, incomplete.Disposition);
        Assert.Null(incomplete.OpenedDocumentIdentity);

        var foreignSession = await new OpenSearchHit(new SyntheticScanner(
                new MarkdownScanResult(ScanStatus.Complete, [new(RelativePath, Content)], SourcePath: Root)))
            .ExecuteAsync(new SyntheticGrantReader("different-workspace", [new(SourceId, Root, true)]),
                Workspace, hit, [new(SourceId, Root, true)], TestContext.Current.CancellationToken);
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, foreignSession.Disposition);
        Assert.Null(foreignSession.OpenedDocumentIdentity);

        var revokedBrowse = new SourceGrant(SourceId, Root, false);
        var deniedBrowser = new SyntheticBrowser(Root,
            [new(RelativePath, Content.Length)], Content);
        var denied = await new BrowseSourceDocuments(deniedBrowser).OpenAsync(
            new SyntheticGrantReader(Workspace, [revokedBrowse]), Workspace, revokedBrowse,
            [new(SourceId, Root, true)], new(RelativePath, Content.Length), TestContext.Current.CancellationToken);
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, denied.Disposition);
        Assert.Null(denied.OpenedDocumentIdentity);
        Assert.Equal(0, deniedBrowser.OpenCalls);
    }

    [Theory]
    [InlineData("/absolute/path.md")]
    [InlineData("../outside.md")]
    [InlineData("notes//topic.md")]
    [InlineData("notes/./topic.md")]
    public void InvalidDocumentIdentityPathsAreRejectedBySharedRules(string path) =>
        Assert.False(SourceDocumentPathRules.IsCanonicalIdentityPath(path));

    [Fact]
    public void SharedPathRulesDoNotTreatMarkdownLinkCharactersAsIdentitySyntax()
    {
        Assert.True(SourceDocumentPathRules.IsCanonicalIdentityPath("notes/topic #2?x=1%.md"));
        Assert.True(SourceDocumentPathRules.IsCanonicalIdentityPath("notes/a:b.md"));
        Assert.True(SourceDocumentPathRules.IsCanonicalIdentityPath(@"notes\topic.md"));
    }

    [Fact]
    [Trait("Suite", "Unit")]
    public void StoredReferenceFactoryRejectsNonCanonicalIdentityAndInvalidRevision()
    {
        var workspace = WorkspaceId.Parse(Workspace);
        var revision = new string('a', 64);

        Assert.True(BookmarkReference.TryCreate(workspace, SourceId, "folder/note.md", revision, out var valid));
        Assert.Equal("folder/note.md", valid!.RelativePath);
        Assert.False(BookmarkReference.TryCreate(workspace, SourceId, "../note.md", revision, out _));
        Assert.False(BookmarkReference.TryCreate(workspace, SourceId, "folder//note.md", revision, out _));
        Assert.False(BookmarkReference.TryCreate(workspace, "../../source", "folder/note.md", revision, out _));
        Assert.False(BookmarkReference.TryCreate(workspace, SourceId, "folder/note.md", new string('A', 64), out _));
    }

    [Fact]
    public void NativeScanPathCanonicalizationDoesNotRewriteUnixBackslashFilenames()
    {
        Assert.True(SourceDocumentPathRules.TryCanonicalizeNativeScanPath(@"nested\topic.md", out var identityPath));
        Assert.Equal(OperatingSystem.IsWindows() ? "nested/topic.md" : @"nested\topic.md", identityPath);
        Assert.False(SourceDocumentPathRules.TryCanonicalizeNativeScanPath("C:/absolute/path.md", out _));
    }

    private static SearchHit Hit(string relativePath = RelativePath) =>
        new(Workspace, SourceId, relativePath, DocumentRevision.Compute(Content), "synthetic snippet");

    private static Task<OpenSearchHitResult> OpenSearch(SearchHit hit, IReadOnlyList<SourceGrant> grants,
        MarkdownScanResult scan) => new OpenSearchHit(new SyntheticScanner(scan)).ExecuteAsync(
        new SyntheticGrantReader(Workspace, grants), Workspace, hit, grants);

    private sealed class SyntheticScanner(MarkdownScanResult result) : IMarkdownSourceScanner
    {
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null) => Task.FromResult(result);
    }

    private sealed class SyntheticBrowser(string root, IReadOnlyList<MarkdownDocumentCandidate> candidates,
        string content) : IMarkdownSourceBrowser
    {
        public int ListCalls { get; private set; }
        public int OpenCalls { get; private set; }

        public Task<MarkdownDocumentListResult> ListAsync(string ignoredRoot,
            CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult(new MarkdownDocumentListResult(
                ScanStatus.Complete, candidates, SourcePath: Path.GetFullPath(root)));
        }

        public Task<MarkdownDocument?> OpenAsync(string ignoredRoot, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            OpenCalls++;
            return Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, content));
        }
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
