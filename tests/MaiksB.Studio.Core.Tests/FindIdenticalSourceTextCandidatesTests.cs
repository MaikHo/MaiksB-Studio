using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class FindIdenticalSourceTextCandidatesTests
{
    private const string Workspace = "workspace-a";
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "identical-text-source");
    private static readonly SourceGrant Grant = new("source-a", Root, true);

    [Fact, Trait("Suite", "Unit")]
    public async Task SameReadTextAtTwoPathsIsReportedThroughTheUseCase()
    {
        var browser = new FakeBrowser();
        var picks = Picks(browser, ("nested/b.md", "same text"), ("a.md", "same text"));

        var result = await Execute(browser, [Grant], picks);

        var candidate = Assert.Single(result.Candidates);
        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.Complete, result.Disposition);
        Assert.Equal(2, candidate.Documents.Count);
        Assert.Equal(new[] { "a.md", "nested/b.md" }, candidate.Documents.Select(item => item.RelativePath));
        Assert.All(candidate.Documents, item => Assert.False(Path.IsPathRooted(item.RelativePath)));
        Assert.Equal(2, browser.ListCallsFor(Grant)); // one bounded inventory for each phase
        Assert.Equal(4, browser.OpenCalls); // current authorized read plus final revision revalidation
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task InventoriesAreBatchedOncePerSourceInEachPhase()
    {
        var secondGrant = new SourceGrant("source-b", Path.Combine(Root, "other"), true);
        var browser = new FakeBrowser();
        var picks = Picks(browser, Grant, ("a.md", "shared"), ("b.md", "shared"))
            .Concat(Picks(browser, secondGrant, ("c.md", "shared"), ("d.md", "shared"))).ToArray();
        var scope = new[] { Grant, secondGrant };

        var result = await Execute(browser, scope, picks);

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.Complete, result.Disposition);
        var group = Assert.Single(result.Candidates);
        Assert.Equal(4, group.Documents.Count);
        Assert.Equal(2, browser.ListCallsFor(Grant));
        Assert.Equal(2, browser.ListCallsFor(secondGrant));
        Assert.Equal(4, browser.OpenCallsFor(Grant));
        Assert.Equal(4, browser.OpenCallsFor(secondGrant));
        foreach (var grant in scope)
        {
            Assert.Equal(1, browser.ListCallsFor(grant, phase: 1));
            Assert.Equal(1, browser.ListCallsFor(grant, phase: 2));
            Assert.Equal(2, browser.OpenCallsFor(grant, phase: 1));
            Assert.Equal(2, browser.OpenCallsFor(grant, phase: 2));
        }
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task RepeatedIdentityIsNeverReportedAsTwoDocuments()
    {
        var browser = new FakeBrowser();
        var same = Assert.Single(Picks(browser, ("same.md", "text")));

        var result = await Execute(browser, [Grant], [same, same]);

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.Complete, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(2, browser.OpenCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task DifferentTextOfSameLengthDoesNotMatch()
    {
        var browser = new FakeBrowser();
        var result = await Execute(browser, [Grant], Picks(browser, ("a.md", "abcd"), ("b.md", "wxyz")));

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.Complete, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(new[] { "a.md", "b.md" }, result.VerifiedDocuments.Select(identity => identity.RelativePath));
        Assert.All(result.VerifiedDocuments, identity => Assert.Equal(Workspace, identity.WorkspaceId));
        Assert.Equal(2, result.VerifiedDocuments.Select(identity => identity.Revision).Distinct().Count());
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task ChangedTextBetweenReadAndFinalRevalidationDiscardsAllCandidates()
    {
        var browser = new FakeBrowser();
        browser.Enqueue("a.md", "same", "diff");
        browser.Enqueue("b.md", "same", "same");

        var result = await Execute(browser, [Grant], Picks(browser, ("a.md", "same"), ("b.md", "same")));

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.RevisionChanged, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Empty(result.VerifiedDocuments);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task RevokedGrantDuringSelectedReadReturnsNoCandidates()
    {
        var revoked = false;
        var browser = new FakeBrowser { OnOpen = () => revoked = true };
        var session = new FakeGrantReader(Workspace, () => revoked ? [] : [Grant]);

        var result = await Execute(browser, session, [Grant], Picks(browser, ("a.md", "same"), ("b.md", "same")));

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(1, browser.OpenCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task RevocationAtFinalGrantRevalidationDiscardsCompletedReads()
    {
        var grantReads = 0;
        var browser = new FakeBrowser();
        var session = new FakeGrantReader(Workspace, () => ++grantReads <= 12 ? [Grant] : [Grant with { IsEnabled = false }]);

        var result = await Execute(browser, session, [Grant], Picks(browser, ("a.md", "same"), ("b.md", "same")));

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(2, browser.ListCallsFor(Grant));
        Assert.Equal(4, browser.OpenCallsFor(Grant));
        Assert.Equal(13, grantReads);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task AmbiguousFinalGrantReadDiscardsCompletedReads()
    {
        var grantReads = 0;
        var browser = new FakeBrowser();
        var reader = new FakeGrantReader(Workspace, () => ++grantReads <= 12 ? [Grant] :
            [Grant, Grant with { Generation = Grant.Generation + 1 }]);
        var result = await Execute(browser, reader, [Grant], Picks(browser, ("a.md", "same"), ("b.md", "same")));
        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(4, browser.OpenCalls);
        Assert.Equal(13, grantReads);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task UnsafeRelativePathIsRejectedByTheBatchBrowseBoundary()
    {
        var browser = new FakeBrowser();
        var invalid = new SelectedSourceDocument(Grant, new MarkdownDocumentCandidate("../outside.md", 4));

        var result = await Execute(browser, [Grant], [invalid]);

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.Unavailable, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(1, browser.ListCallsFor(Grant));
        Assert.Equal(0, browser.OpenCallsFor(Grant));
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task DifferentWorkspaceSessionIsRejectedBeforeReading()
    {
        var browser = new FakeBrowser();

        var result = await Execute(browser, new FakeGrantReader("workspace-b", () => [Grant]), [Grant],
            Picks(browser, ("a.md", "same"), ("b.md", "same")));

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(0, browser.OpenCalls);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task CancellationDuringNonCooperativeReadDiscardsLateResult()
    {
        using var cancellation = new CancellationTokenSource();
        var openStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var browser = new FakeBrowser
        {
            OnOpenAsync = async () =>
            {
                openStarted.TrySetResult();
                await releaseOpen.Task;
            }
        };
        var operation = Execute(browser, [Grant], Picks(browser, ("a.md", "same"), ("b.md", "same")), cancellation.Token);
        await openStarted.Task;
        cancellation.Cancel();
        releaseOpen.TrySetResult();

        var result = await operation;

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.Cancelled, result.Disposition);
        Assert.Empty(result.Candidates);
    }

    [Fact, Trait("Suite", "Unit")]
    public async Task SelectionLimitIsDeterministicAndStopsBeforeOpening()
    {
        var browser = new FakeBrowser();
        var tooMany = Enumerable.Range(0, FindIdenticalSourceTextCandidates.MaximumSelectedDocuments + 1)
            .Select(index => new SelectedSourceDocument(Grant,
                new MarkdownDocumentCandidate($"doc-{index:D3}.md", 4))).ToArray();

        var result = await Execute(browser, [Grant], tooMany);

        Assert.Equal(FindIdenticalSourceTextCandidatesDisposition.InvalidSelection, result.Disposition);
        Assert.Empty(result.Candidates);
        Assert.Equal(0, browser.OpenCalls);
    }

    private static SelectedSourceDocument[] Picks(FakeBrowser browser, params (string Path, string Content)[] files) =>
        Picks(browser, Grant, files);

    private static SelectedSourceDocument[] Picks(FakeBrowser browser, SourceGrant grant,
        params (string Path, string Content)[] files)
    {
        foreach (var file in files) browser.Ensure(grant.Root, file.Path, file.Content);
        return files.Select(file => new SelectedSourceDocument(grant,
                new MarkdownDocumentCandidate(file.Path, System.Text.Encoding.UTF8.GetByteCount(file.Content))))
            .ToArray();
    }

    private static Task<FindIdenticalSourceTextCandidatesResult> Execute(FakeBrowser browser,
        IReadOnlyList<SourceGrant> grants, IReadOnlyList<SelectedSourceDocument> picks,
        CancellationToken cancellationToken = default) =>
        Execute(browser, new FakeGrantReader(Workspace, () => grants), grants, picks, cancellationToken);

    private static Task<FindIdenticalSourceTextCandidatesResult> Execute(FakeBrowser browser, FakeGrantReader session,
        IReadOnlyList<SourceGrant> grants, IReadOnlyList<SelectedSourceDocument> picks,
        CancellationToken cancellationToken = default) =>
        new FindIdenticalSourceTextCandidates(new BrowseSourceDocuments(browser))
            .ExecuteAsync(session, Workspace, grants, picks, cancellationToken);

    private sealed class FakeGrantReader(string workspaceId, Func<IReadOnlyList<SourceGrant>> read) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId { get; } = workspaceId;
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            if (!string.Equals(workspaceId, WorkspaceId, StringComparison.Ordinal))
                throw new InvalidOperationException("wrong workspace");
            return Task.FromResult(read());
        }
    }

    private sealed class FakeBrowser : IMarkdownSourceBrowser
    {
        private readonly Dictionary<(string Root, string Path), Queue<string>> _content = new();
        private readonly Dictionary<string, int> _listCallsByRoot = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _openCallsByRoot = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Root, int Phase), int> _listCallsByPhase = new();
        private readonly Dictionary<(string Root, int Phase), int> _openCallsByPhase = new();
        private readonly Dictionary<string, int> _currentPhaseByRoot = new(StringComparer.Ordinal);

        public int ListCalls { get; private set; }
        public int OpenCalls { get; private set; }
        public Action? OnOpen { get; init; }
        public Func<Task>? OnOpenAsync { get; init; }

        public int ListCallsFor(SourceGrant grant) => _listCallsByRoot.GetValueOrDefault(Path.GetFullPath(grant.Root));
        public int OpenCallsFor(SourceGrant grant) => _openCallsByRoot.GetValueOrDefault(Path.GetFullPath(grant.Root));
        public int ListCallsFor(SourceGrant grant, int phase) =>
            _listCallsByPhase.GetValueOrDefault((Path.GetFullPath(grant.Root), phase));
        public int OpenCallsFor(SourceGrant grant, int phase) =>
            _openCallsByPhase.GetValueOrDefault((Path.GetFullPath(grant.Root), phase));

        public void Enqueue(string path, params string[] content) =>
            _content[(Path.GetFullPath(Root), path)] = new Queue<string>(content);

        public void Ensure(string root, string path, string content)
        {
            var key = (Path.GetFullPath(root), path);
            if (!_content.ContainsKey(key)) _content.Add(key, new Queue<string>([content]));
        }

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            var canonicalRoot = Path.GetFullPath(root);
            ListCalls++;
            var phase = ListCallsForRoot(canonicalRoot) + 1;
            _currentPhaseByRoot[canonicalRoot] = phase;
            _listCallsByRoot[canonicalRoot] = phase;
            _listCallsByPhase[(canonicalRoot, phase)] = 1;
            var candidates = _content.Where(pair => string.Equals(pair.Key.Root, canonicalRoot, StringComparison.Ordinal))
                .Select(pair => new MarkdownDocumentCandidate(pair.Key.Path,
                    System.Text.Encoding.UTF8.GetByteCount(pair.Value.Peek()))).ToArray();
            return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete, candidates,
                SourcePath: canonicalRoot));
        }

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            OpenCalls++;
            var canonicalRoot = Path.GetFullPath(root);
            _openCallsByRoot[canonicalRoot] = OpenCallsForRoot(canonicalRoot) + 1;
            var phase = _currentPhaseByRoot.GetValueOrDefault(canonicalRoot);
            _openCallsByPhase[(canonicalRoot, phase)] = _openCallsByPhase.GetValueOrDefault((canonicalRoot, phase)) + 1;
            OnOpen?.Invoke();
            if (OnOpenAsync is not null) await OnOpenAsync();
            if (!_content.TryGetValue((canonicalRoot, candidate.RelativePath), out var content)) return null;
            var text = content.Count > 1 ? content.Dequeue() : content.Peek();
            return new(candidate.RelativePath, text);
        }

        private int ListCallsForRoot(string root) => _listCallsByRoot.GetValueOrDefault(root);
        private int OpenCallsForRoot(string root) => _openCallsByRoot.GetValueOrDefault(root);
    }
}
