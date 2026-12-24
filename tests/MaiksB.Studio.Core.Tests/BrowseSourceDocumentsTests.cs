using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class BrowseSourceDocumentsTests
{
    private const string Workspace = "workspace-a";
    private static readonly SourceGrant Grant = new("source-a", Path.Combine(Path.GetTempPath(), "source-a"), true);

    [Fact, Trait("Suite", "Unit")]
    public void RelativeLinkResolvesFromOriginDirectoryAndReturnsOnlyListedCandidate()
    {
        var root = new MarkdownDocumentCandidate("guide.md", 1);
        var nested = new MarkdownDocumentCandidate("docs/guide.md", 2);
        var other = new MarkdownDocumentCandidate("other/guide.md", 3);
        MarkdownDocumentCandidate[] candidates = [root, nested, other];

        Assert.Same(nested, BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "./guide.md", candidates));
        Assert.Same(root, BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "../guide.md", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "other/guide.md", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("index.md", "../guide.md", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "https://host/guide.md", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "/guide.md", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "guide.md#section", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "guide.md?download=1", candidates));
    }

    [Fact, Trait("Suite", "Unit")]
    public void RelativeLinkClassificationDistinguishesSnapshotMissesAndAmbiguityWithoutAuthority()
    {
        var unique = new MarkdownDocumentCandidate("docs/unique.md", 3);
        var repeated = new MarkdownDocumentCandidate("docs/repeated.md", 4);
        MarkdownDocumentCandidate[] candidates = [unique, repeated, new("docs/repeated.md", 8)];
        var resolved = BrowseSourceDocuments.ClassifyRelativeTarget("docs/index.md", "./unique.md", candidates);
        Assert.Equal(RelativeLinkDisposition.Resolved, resolved.Disposition);
        Assert.Same(unique, resolved.Candidate);
        Assert.Equal(new RelativeLinkResolution(RelativeLinkDisposition.NotListed),
            BrowseSourceDocuments.ClassifyRelativeTarget("docs/index.md", "missing.md", candidates));
        Assert.Equal(new RelativeLinkResolution(RelativeLinkDisposition.Ambiguous),
            BrowseSourceDocuments.ClassifyRelativeTarget("docs/index.md", "repeated.md", candidates));
        Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", "repeated.md", candidates));
        foreach (var target in new[] { "../../outside.md", "https://example.invalid/a", "/absolute.md",
                     "unique.md#part", "unique.md?query", "a%2fb.md", "a\\b.md" })
        {
            Assert.Equal(new RelativeLinkResolution(RelativeLinkDisposition.Invalid),
                BrowseSourceDocuments.ClassifyRelativeTarget("docs/index.md", target, candidates));
            Assert.Null(BrowseSourceDocuments.ResolveRelativeTarget("docs/index.md", target, candidates));
        }
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task ListingRequiresCurrentScopeAndAnActiveBoundGrant()
    {
        var browser = new FakeBrowser();
        var useCase = new BrowseSourceDocuments(browser);
        var session = new FakeGrantReader(Workspace, [Grant]);

        var outside = await useCase.ListAsync(session, Workspace, Grant, []);
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, outside.Disposition);
        Assert.Equal(0, browser.ListCalls);

        var listed = await useCase.ListAsync(session, Workspace, Grant, [Grant]);
        Assert.Equal(BrowseSourceDisposition.Complete, listed.Disposition);
        Assert.Single(listed.Candidates);
        Assert.Equal(2, session.ReadCalls);
        Assert.Equal(1, browser.ListCalls);
        Assert.Equal(0, browser.OpenCalls);

        browser.ResetCounts();
        var invalidPath = Grant with { Root = Grant.Root + "\0invalid" };
        var invalid = await useCase.ListAsync(session, Workspace, invalidPath, [invalidPath]);
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, invalid.Disposition);
        Assert.Equal(0, browser.ListCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task RevocationDuringListingDiscardsCandidates()
    {
        var browser = new FakeBrowser();
        var session = new FakeGrantReader(Workspace, [Grant], [Grant with { IsEnabled = false }]);
        var result = await new BrowseSourceDocuments(browser).ListAsync(session, Workspace, Grant, [Grant]);

        Assert.Equal(BrowseSourceDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(2, session.ReadCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task OpenRelistsAndRequiresExactCandidateMembershipBeforeReading()
    {
        var browser = new FakeBrowser();
        var useCase = new BrowseSourceDocuments(browser);
        var session = new FakeGrantReader(Workspace, [Grant]);
        var candidate = new MarkdownDocumentCandidate("folder/note.md", 4);

        var opened = await useCase.OpenAsync(session, Workspace, Grant, [Grant], candidate);

        Assert.Equal(BrowseSourceDisposition.Complete, opened.Disposition);
        Assert.Equal("text", opened.Document?.Content);
        Assert.Equal(1, browser.ListCalls);
        Assert.Equal(1, browser.OpenCalls);
        Assert.Equal(3, session.ReadCalls);

        browser.Candidates = [candidate with { Length = 5 }];
        browser.ResetCounts();
        var rejected = await useCase.OpenAsync(session, Workspace, Grant, [Grant], candidate);
        Assert.Equal(BrowseSourceDisposition.Unavailable, rejected.Disposition);
        Assert.Equal("candidate-unavailable", rejected.ErrorCode);
        Assert.Null(rejected.Document);
        Assert.Equal(0, browser.OpenCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task MissingCandidateIsUnavailableButARevokedGrantStillFailsClosed()
    {
        var candidate = new MarkdownDocumentCandidate("folder/note.md", 4);
        var browser = new FakeBrowser { Candidates = [] };
        var active = new FakeGrantReader(Workspace, [Grant]);
        var missing = await new BrowseSourceDocuments(browser).OpenAsync(active, Workspace, Grant, [Grant], candidate);
        Assert.Equal(BrowseSourceDisposition.Unavailable, missing.Disposition);
        Assert.Equal("candidate-unavailable", missing.ErrorCode);
        Assert.Null(missing.Document);
        Assert.Equal(0, browser.OpenCalls);

        var revoked = new FakeGrantReader(Workspace, [Grant], [Grant with { IsEnabled = false }]);
        var denied = await new BrowseSourceDocuments(browser).OpenAsync(revoked, Workspace, Grant, [Grant], candidate);
        Assert.Equal(BrowseSourceDisposition.NotAuthorized, denied.Disposition);
        Assert.Null(denied.Document);
        Assert.Equal(0, browser.OpenCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task GrantChangedAfterOpeningPreventsDocumentPublication()
    {
        var browser = new FakeBrowser();
        var session = new FakeGrantReader(Workspace, [Grant], [Grant], [Grant with { IsEnabled = false }]);
        var result = await new BrowseSourceDocuments(browser).OpenAsync(session, Workspace, Grant, [Grant],
            new MarkdownDocumentCandidate("folder/note.md", 4));

        Assert.Equal(BrowseSourceDisposition.NotAuthorized, result.Disposition);
        Assert.Null(result.Document);
        Assert.Equal(1, browser.OpenCalls);
        Assert.Equal(3, session.ReadCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task CancellationAfterCandidateRelistingStopsBeforeOpening()
    {
        using var cancellation = new CancellationTokenSource();
        var browser = new FakeBrowser { AfterList = cancellation.Cancel };
        var session = new FakeGrantReader(Workspace, [Grant]);
        var result = await new BrowseSourceDocuments(browser).OpenAsync(session, Workspace, Grant, [Grant],
            new MarkdownDocumentCandidate("folder/note.md", 4), cancellation.Token);

        Assert.Equal(BrowseSourceDisposition.Cancelled, result.Disposition);
        Assert.Null(result.Document);
        Assert.Equal(0, browser.OpenCalls);
    }

    private sealed class FakeGrantReader(string workspaceId, params IReadOnlyList<SourceGrant>[] reads) : IWorkspaceSourceGrantReader
    {
        private int _readIndex;
        public string WorkspaceId { get; } = workspaceId;
        public int ReadCalls => _readIndex;
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            if (workspaceId != WorkspaceId) throw new InvalidOperationException("wrong workspace");
            var index = Math.Min(Interlocked.Increment(ref _readIndex) - 1, reads.Length - 1);
            return Task.FromResult(reads[index]);
        }
    }

    private sealed class FakeBrowser : IMarkdownSourceBrowser
    {
        private readonly string _root = Path.GetFullPath(Grant.Root);
        public MarkdownDocumentCandidate[] Candidates { get; set; } = [new("folder/note.md", 4)];
        public Action? AfterList { get; set; }
        public int ListCalls { get; private set; }
        public int OpenCalls { get; private set; }
        public void ResetCounts() { ListCalls = 0; OpenCalls = 0; }
        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            ListCalls++;
            AfterList?.Invoke();
            return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete, Candidates, SourcePath: _root));
        }
        public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            OpenCalls++;
            return Task.FromResult<MarkdownDocument?>(new(candidate.RelativePath, "text"));
        }
    }
}
