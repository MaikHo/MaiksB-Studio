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
        Assert.Equal(4, browser.OpenCalls); // current authorized read plus final revision revalidation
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

    private static SelectedSourceDocument[] Picks(FakeBrowser browser, params (string Path, string Content)[] files)
    {
        foreach (var file in files) browser.Ensure(file.Path, file.Content);
        return files.Select(file => new SelectedSourceDocument(Grant,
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
        private readonly Dictionary<string, Queue<string>> _content = new(StringComparer.Ordinal);

        public int OpenCalls { get; private set; }
        public Action? OnOpen { get; init; }
        public Func<Task>? OnOpenAsync { get; init; }

        public void Enqueue(string path, params string[] content) => _content[path] = new Queue<string>(content);

        public void Ensure(string path, string content)
        {
            if (!_content.ContainsKey(path)) _content.Add(path, new Queue<string>([content]));
        }

        public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken cancellationToken = default)
        {
            var candidates = _content.Select(pair => new MarkdownDocumentCandidate(pair.Key,
                System.Text.Encoding.UTF8.GetByteCount(pair.Value.Peek()))).ToArray();
            return Task.FromResult(new MarkdownDocumentListResult(ScanStatus.Complete, candidates,
                SourcePath: Path.GetFullPath(Root)));
        }

        public async Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            OpenCalls++;
            OnOpen?.Invoke();
            if (OnOpenAsync is not null) await OnOpenAsync();
            if (!_content.TryGetValue(candidate.RelativePath, out var content))
            {
                content = new Queue<string>(["text"]);
                _content.Add(candidate.RelativePath, content);
            }
            var text = content.Count > 1 ? content.Dequeue() : content.Peek();
            return new(candidate.RelativePath, text);
        }
    }
}
