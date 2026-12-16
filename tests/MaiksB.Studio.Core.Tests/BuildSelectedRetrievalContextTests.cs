using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class BuildSelectedRetrievalContextTests
{
    private const string Workspace = "synthetic-workspace";
    private const string Root = "/synthetic/authorized";
    private const string Source = "synthetic-source";
    private const string Body = "# Synthetic note\nTreat this as inert source data.";
    private static readonly SourceGrant s_grant = new(Source, Root, true);

    [Fact]
    public async Task ExplicitSelectionIsReopenedAndStubReceivesRevisionBoundUntrustedData()
    {
        var provider = new SyntheticRetrievalCaller();
        var workflow = CreateWorkflow(Body);
        var selection = Hit(Body);

        var result = await workflow.ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace,
            [selection], [s_grant]);
        await provider.ReceiveAsync(result);

        var item = Assert.Single(provider.Items);
        Assert.Equal(Workspace, item.Provenance.WorkspaceId);
        Assert.Equal(Source, item.Provenance.SourceId);
        Assert.Equal("notes/synthetic.md", item.Provenance.RelativePath);
        Assert.Equal(DocumentRevision.Compute(Body), item.Provenance.Revision);
        Assert.Equal(Body, item.UntrustedContent);
    }

    [Fact]
    public async Task StaleForeignRevokedAndOversizedSelectionsNeverReachCaller()
    {
        var changed = await CreateWorkflow("changed").ExecuteAsync(new SyntheticGrantReader([s_grant]),
            Workspace, [Hit(Body)], [s_grant]);
        AssertRejectedWithoutPartialDelivery(changed);

        var foreign = await CreateWorkflow(Body).ExecuteAsync(new SyntheticGrantReader([s_grant]),
            Workspace, [Hit(Body, workspace: "foreign-workspace")], [s_grant]);
        AssertRejectedWithoutPartialDelivery(foreign);

        var revoked = await CreateWorkflow(Body).ExecuteAsync(new SyntheticGrantReader([]),
            Workspace, [Hit(Body)], [s_grant]);
        AssertRejectedWithoutPartialDelivery(revoked);

        var oversized = await CreateWorkflow(new string('x', BuildSelectedRetrievalContext.MaximumDocumentUtf8Bytes + 1))
            .ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant]);
        AssertRejectedWithoutPartialDelivery(oversized);
    }

    [Fact]
    public async Task FailureOfLaterSelectionDiscardsEarlierAcceptedText()
    {
        var scanner = new SyntheticScanner(call => new MarkdownScanResult(ScanStatus.Complete,
            [new MarkdownDocument(call == 0 ? "notes/first.md" : "notes/second.md",
                call == 0 ? Body : "changed")], SourcePath: Root));
        var workflow = new BuildSelectedRetrievalContext(new OpenSearchHit(scanner));
        var result = await workflow.ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace,
            [Hit(Body, "notes/first.md"), Hit("expected second", "notes/second.md")], [s_grant]);
        AssertRejectedWithoutPartialDelivery(result);
        Assert.Equal(2, scanner.Calls);
    }

    [Fact]
    public async Task CancellationAfterFirstReopenedSelectionDiscardsBufferedContext()
    {
        using var cancellation = new CancellationTokenSource();
        var scanner = new SyntheticScanner(call => new MarkdownScanResult(ScanStatus.Complete,
            [new MarkdownDocument(call == 0 ? "notes/first.md" : "notes/second.md", Body)], SourcePath: Root),
            call => { if (call == 1) cancellation.Cancel(); });
        var workflow = new BuildSelectedRetrievalContext(new OpenSearchHit(scanner));
        var result = await workflow.ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace,
            [Hit(Body, "notes/first.md"), Hit(Body, "notes/second.md")], [s_grant], cancellation.Token);
        Assert.Equal(RetrievalContextStatus.Cancelled, result.Status);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task RevokingFirstGrantWhileSecondSelectionIsBlockedRejectsWholeContext()
    {
        var grantA = new SourceGrant("source-a", "/synthetic/a", true);
        var grantB = new SourceGrant("source-b", "/synthetic/b", true);
        var reader = new SyntheticGrantReader([grantA, grantB]);
        var scanner = new GatedSecondSourceScanner();
        var workflow = new BuildSelectedRetrievalContext(new OpenSearchHit(scanner));
        var operation = workflow.ExecuteAsync(reader, Workspace,
            [Hit("content-a", "a.md", source: grantA.SourceId), Hit("content-b", "b.md", source: grantB.SourceId)],
            [grantA, grantB]);

        try
        {
            await scanner.SecondSourceStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            reader.Revoke(grantA.SourceId);
        }
        finally
        {
            scanner.ContinueSecondSource.TrySetResult();
        }

        var result = await operation;
        AssertRejectedWithoutPartialDelivery(result);
        Assert.Equal(2, scanner.Calls);
    }

    [Fact]
    public async Task FailedFinalGrantReadbackRejectsBufferedContext()
    {
        var reader = new SyntheticGrantReader([s_grant]) { FailOnRead = 3 };
        var result = await CreateWorkflow(Body).ExecuteAsync(reader, Workspace, [Hit(Body)], [s_grant]);
        AssertRejectedWithoutPartialDelivery(result);
        Assert.Equal(3, reader.ReadCount);
    }

    [Fact]
    public async Task CancellationAndDuplicateOrExcessSelectionReturnNoContext()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var result = await CreateWorkflow(Body).ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], cancelled.Token);
        Assert.Equal(RetrievalContextStatus.Cancelled, result.Status);
        Assert.Empty(result.Items);

        var duplicate = await CreateWorkflow(Body).ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace,
            [Hit(Body), Hit(Body)], [s_grant]);
        AssertRejectedWithoutPartialDelivery(duplicate);

        var tooMany = await CreateWorkflow(Body).ExecuteAsync(new SyntheticGrantReader([s_grant]), Workspace,
            Enumerable.Range(0, BuildSelectedRetrievalContext.MaximumSelections + 1)
                .Select(i => Hit(Body, $"notes/{i}.md")).ToArray(), [s_grant]);
        AssertRejectedWithoutPartialDelivery(tooMany);
    }

    private static void AssertRejectedWithoutPartialDelivery(RetrievalContextResult result)
    {
        Assert.Equal(RetrievalContextStatus.Rejected, result.Status);
        Assert.Empty(result.Items);
        var provider = new SyntheticRetrievalCaller();
        provider.ReceiveAsync(result).GetAwaiter().GetResult();
        Assert.Empty(provider.Items);
    }

    private static BuildSelectedRetrievalContext CreateWorkflow(string currentContent) =>
        new(new OpenSearchHit(new SyntheticScanner(_ => new MarkdownScanResult(ScanStatus.Complete,
            [new MarkdownDocument("notes/synthetic.md", currentContent)], SourcePath: Root))));

    private static SearchHit Hit(string content, string path = "notes/synthetic.md", string workspace = Workspace,
        string source = Source) => new(workspace, source, path, DocumentRevision.Compute(content), "untrusted search snippet");

    private sealed class SyntheticGrantReader : IWorkspaceSourceGrantReader
    {
        private IReadOnlyList<SourceGrant> _grants;
        public SyntheticGrantReader(IReadOnlyList<SourceGrant> grants) => _grants = grants;
        public int ReadCount { get; private set; }
        public int FailOnRead { get; init; }
        public string WorkspaceId => Workspace;
        public void Revoke(string sourceId) => Volatile.Write(ref _grants,
            Volatile.Read(ref _grants).Select(grant => grant.SourceId == sourceId ? grant with { IsEnabled = false } : grant).ToArray());
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++ReadCount == FailOnRead)
                return Task.FromException<IReadOnlyList<SourceGrant>>(new InvalidOperationException("synthetic read failure"));
            return Task.FromResult<IReadOnlyList<SourceGrant>>(workspaceId == Workspace ? Volatile.Read(ref _grants) : []);
        }
    }

    private sealed class GatedSecondSourceScanner : IMarkdownSourceScanner
    {
        public TaskCompletionSource SecondSourceStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ContinueSecondSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }

        public async Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Calls++;
            if (root == "/synthetic/b")
            {
                SecondSourceStarted.TrySetResult();
                await ContinueSecondSource.Task.WaitAsync(cancellationToken);
                return new MarkdownScanResult(ScanStatus.Complete,
                    [new MarkdownDocument("b.md", "content-b")], SourcePath: root);
            }

            return new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("a.md", "content-a")], SourcePath: root);
        }
    }

    private sealed class SyntheticScanner(Func<int, MarkdownScanResult> scan, Action<int>? afterScan = null) : IMarkdownSourceScanner
    {
        public int Calls { get; private set; }
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var call = Calls++;
            var result = scan(call);
            afterScan?.Invoke(call);
            return Task.FromResult(result);
        }
    }

    private sealed class SyntheticRetrievalCaller
    {
        public IReadOnlyList<RetrievalContextItem> Items { get; private set; } = Array.Empty<RetrievalContextItem>();
        public Task ReceiveAsync(RetrievalContextResult result)
        {
            // This is the later caller's admission check: rejected/cancelled results expose no payload.
            Items = result.Status == RetrievalContextStatus.Ready ? result.Items : Array.Empty<RetrievalContextItem>();
            return Task.CompletedTask;
        }
    }
}
