using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class OpenSearchHitTests
{
    private const string WorkspaceId = "workspace";
    private const string Root = "/authorized/source";
    private const string Content = "synthetic content for a revision-bound hit";

    [Fact]
    public async Task WrongWorkspaceOrHitBindingDoesNotCallGrantPortOrScanner()
    {
        foreach (var (sessionId, explicitWorkspaceId, hitWorkspaceId) in new[]
                 {
                     (WorkspaceId, "other-workspace", WorkspaceId),
                     (WorkspaceId, WorkspaceId, "other-workspace"),
                     ("other-workspace", WorkspaceId, WorkspaceId)
                 })
        {
            var session = new FakeSession(sessionId, [new("source", Root, true)]);
            var scanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)));
            var result = await new OpenSearchHit(scanner).ExecuteAsync(session, explicitWorkspaceId,
                Hit(workspaceId: hitWorkspaceId), [new("source", Root, true)]);
            Assert.Equal(OpenSearchHitDisposition.NotAuthorized, result.Disposition);
            Assert.Equal(0, session.GrantReads);
            Assert.Equal(0, scanner.Calls);
        }
    }

    [Fact]
    public async Task SourceOutsideHostScopeOrMissingDisabledMovedGrantDoesNotScan()
    {
        var outsideScopeSession = new FakeSession(WorkspaceId, [new("source", Root, true)]);
        var outsideScopeScanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)));
        var outsideScope = await new OpenSearchHit(outsideScopeScanner).ExecuteAsync(outsideScopeSession,
            WorkspaceId, Hit(), []);
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, outsideScope.Disposition);
        Assert.Equal(0, outsideScopeSession.GrantReads);
        Assert.Equal(0, outsideScopeScanner.Calls);

        foreach (var grants in new IReadOnlyList<SourceGrant>[]
                 {
                     [],
                     [new("source", Root, false)],
                     [new("source", "/different/root", true)]
                 })
        {
            var session = new FakeSession(WorkspaceId, grants);
            var scanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)));
            var result = await new OpenSearchHit(scanner).ExecuteAsync(session, WorkspaceId, Hit(), [new("source", Root, true)]);
            Assert.Equal(OpenSearchHitDisposition.NotAuthorized, result.Disposition);
            Assert.Equal(1, session.GrantReads);
            Assert.Equal(0, scanner.Calls);
        }
    }

    [Fact]
    public async Task GrantDisabledOrMovedAfterScanDoesNotReturnDocument()
    {
        foreach (var changed in new[]
                 {
                     new SourceGrant("source", Root, false),
                     new SourceGrant("source", "/moved/root", true)
                 })
        {
            var session = new FakeSession(WorkspaceId, [new("source", Root, true)])
            {
                GrantsByRead = [[new("source", Root, true)], [changed]]
            };
            var scanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)));
            var result = await new OpenSearchHit(scanner).ExecuteAsync(session, WorkspaceId, Hit(), [new("source", Root, true)]);
            Assert.Equal(OpenSearchHitDisposition.NotAuthorized, result.Disposition);
            Assert.Equal(2, session.GrantReads);
            Assert.Equal(1, scanner.Calls);
            Assert.Null(result.Document);
            Assert.Null(result.Scan);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AmbiguousGrantReadbackNeverOpensDocument(bool afterScan, bool conflictingFirst)
    {
        SourceGrant active = new("source", Root, true);
        SourceGrant conflict = new("source", Root, false);
        SourceGrant[] duplicate = conflictingFirst ? [conflict, active] : [active, conflict];
        var session = new FakeSession(WorkspaceId, [active])
        {
            GrantsByRead = afterScan ? [[active], duplicate] : [duplicate]
        };
        var scanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)));
        var result = await new OpenSearchHit(scanner).ExecuteAsync(session, WorkspaceId, Hit(), [active]);
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, result.Disposition);
        Assert.Equal(afterScan ? 1 : 0, scanner.Calls);
        Assert.Null(result.Document);
        Assert.Null(result.Scan);
        Assert.Null(result.Grant);
    }

    [Fact]
    public async Task AmbiguousHostScopeNeverReadsGrantPort()
    {
        SourceGrant active = new("source", Root, true);
        var session = new FakeSession(WorkspaceId, [active]);
        var scanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)));
        var result = await new OpenSearchHit(scanner).ExecuteAsync(session, WorkspaceId, Hit(),
            [active, new("source", Root, false)]);
        Assert.Equal(OpenSearchHitDisposition.NotAuthorized, result.Disposition);
        Assert.Equal(0, session.GrantReads);
        Assert.Equal(0, scanner.Calls);
    }

    [Fact]
    public async Task CompleteBoundScanOpensOnlyExactPathAndMatchingRevision()
    {
        var matching = new FakeScanner(Complete(Root,
            new MarkdownDocument("nested/note.md", Content), new MarkdownDocument("other.md", "different")));
        var matchingSession = new FakeSession(WorkspaceId, [new("source", Root, true)]);
        var result = await new OpenSearchHit(matching).ExecuteAsync(
            matchingSession, WorkspaceId,
            Hit(relativePath: "nested/note.md"), [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.Opened, result.Disposition);
        Assert.Equal(Root, result.Scan?.SourcePath);
        Assert.Equal("nested/note.md", result.Document?.RelativePath);

        var changed = new FakeScanner(Complete(Root, new MarkdownDocument("nested/note.md", "changed content")));
        var staleRevision = await new OpenSearchHit(changed).ExecuteAsync(
            new FakeSession(WorkspaceId, [new("source", Root, true)]), WorkspaceId, Hit(relativePath: "nested/note.md"),
            [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.Stale, staleRevision.Disposition);
        Assert.Null(staleRevision.Document);
        Assert.Null(staleRevision.Scan);

        var missingPath = new FakeScanner(Complete(Root, new MarkdownDocument("other.md", Content)));
        var stalePath = await new OpenSearchHit(missingPath).ExecuteAsync(
            new FakeSession(WorkspaceId, [new("source", Root, true)]), WorkspaceId, Hit(relativePath: "missing.md"),
            [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.Stale, stalePath.Disposition);
        Assert.Null(stalePath.Document);
    }

    [Theory]
    [InlineData(ScanStatus.Incomplete)]
    [InlineData(ScanStatus.Unreachable)]
    [InlineData(ScanStatus.Excluded)]
    [InlineData(ScanStatus.Failed)]
    [InlineData(ScanStatus.Cancelled)]
    public async Task RejectedScanIsUnavailableAndNeverStale(ScanStatus status)
    {
        var session = new FakeSession(WorkspaceId, [new("source", Root, true)]);
        var scanner = new FakeScanner(new MarkdownScanResult(status, [new MarkdownDocument("note.md", Content)], SourcePath: Root));
        var result = await new OpenSearchHit(scanner).ExecuteAsync(session, WorkspaceId, Hit(), [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.Unavailable, result.Disposition);
        Assert.Equal(status, result.ScanStatus);
        Assert.Null(result.Scan);
        Assert.Null(result.Document);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/foreign/root")]
    public async Task CompleteScanWithMissingOrForeignRootPayloadIsUnavailable(string? scanRoot)
    {
        var session = new FakeSession(WorkspaceId, [new("source", Root, true)]);
        var scanner = new FakeScanner(Complete(scanRoot, new MarkdownDocument("note.md", Content)));
        var result = await new OpenSearchHit(scanner).ExecuteAsync(session, WorkspaceId, Hit(), [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.Unavailable, result.Disposition);
        Assert.Equal(ScanStatus.Failed, result.ScanStatus);
        Assert.Null(result.Document);
        Assert.Null(result.Scan);
        Assert.Equal(1, scanner.Calls);
    }

    [Fact]
    public async Task CancellationAndPersistenceOrUnexpectedFailuresRemainDistinct()
    {
        using var cancellation = new CancellationTokenSource();
        var cancelledScanner = new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)), () => cancellation.Cancel());
        var cancelled = await new OpenSearchHit(cancelledScanner).ExecuteAsync(
            new FakeSession(WorkspaceId, [new("source", Root, true)]), WorkspaceId, Hit(),
            [new("source", Root, true)], cancellation.Token);
        Assert.Equal(OpenSearchHitDisposition.Cancelled, cancelled.Disposition);
        Assert.Null(cancelled.Document);

        var expectedSession = new FakeSession(WorkspaceId, [new("source", Root, true)])
        { GrantReadFailure = new WorkspacePersistenceException() };
        var expected = await new OpenSearchHit(new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content))))
            .ExecuteAsync(expectedSession, WorkspaceId, Hit(), [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.ExpectedFailure, expected.Disposition);

        var unexpected = await new OpenSearchHit(new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content)),
                failure: new InvalidOperationException("synthetic adapter failure")))
            .ExecuteAsync(new FakeSession(WorkspaceId, [new("source", Root, true)]), WorkspaceId, Hit(), [new("source", Root, true)]);
        Assert.Equal(OpenSearchHitDisposition.UnexpectedFailure, unexpected.Disposition);
    }

    [Fact]
    public async Task RevisionObservationDoesNotTreatMissingOrAmbiguousDocumentsAsChangedText()
    {
        SourceGrant grant = new("source", Root, true);
        var opened = await new OpenSearchHit(new FakeScanner(Complete(Root, new MarkdownDocument("note.md", Content))))
            .ExecuteAsync(new FakeSession(WorkspaceId, [grant]), WorkspaceId, Hit(), [grant]);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        Assert.Null(SourceRevisionObservation.Observe(identity, Complete(Root, new MarkdownDocument("note.md", Content))));
        var changed = Assert.IsType<SourceRevisionObservation>(SourceRevisionObservation.Observe(identity,
            Complete(Root, new MarkdownDocument("note.md", "different"))));
        Assert.Equal(SourceRevisionDifferenceKind.Changed, changed.Kind);
        Assert.Equal("note.md", changed.RelativePath);
        Assert.Equal(identity.Revision, changed.DisplayedRevision);
        Assert.Equal(DocumentRevision.Compute("different"), changed.ScannedRevision);
        var missing = Assert.IsType<SourceRevisionObservation>(SourceRevisionObservation.Observe(identity, Complete(Root)));
        Assert.Equal(SourceRevisionDifferenceKind.Missing, missing.Kind);
        Assert.Null(missing.ScannedRevision);
        var ambiguous = Assert.IsType<SourceRevisionObservation>(SourceRevisionObservation.Observe(identity,
            Complete(Root, new MarkdownDocument("note.md", Content), new MarkdownDocument("note.md", "different"))));
        Assert.Equal(SourceRevisionDifferenceKind.Ambiguous, ambiguous.Kind);
        Assert.Null(ambiguous.ScannedRevision);
        Assert.Null(SourceRevisionObservation.Observe(identity, new MarkdownScanResult(ScanStatus.Incomplete, [], SourcePath: Root)));
    }

    [Fact]
    public void DocumentRevisionMatchesStoredLowercaseSha256Convention()
    {
        Assert.Equal("33dfba5a55d857b37593a891af012ea79467dc417d0cccb942dc33d0525d638c",
            DocumentRevision.Compute(Content));
    }

    private static SearchHit Hit(string workspaceId = WorkspaceId, string relativePath = "note.md") =>
        new(workspaceId, "source", relativePath, DocumentRevision.Compute(Content), "synthetic");

    private static MarkdownScanResult Complete(string? root, params MarkdownDocument[] documents) =>
        new(ScanStatus.Complete, documents, SourcePath: root);

    private sealed class FakeScanner(MarkdownScanResult result, Action? afterScan = null, Exception? failure = null)
        : IMarkdownSourceScanner
    {
        public int Calls { get; private set; }
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Calls++;
            if (failure is not null) throw failure;
            afterScan?.Invoke();
            return Task.FromResult(result);
        }
    }

    private sealed class FakeSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId { get; } = id;
        public int GrantReads { get; private set; }
        public IReadOnlyList<IReadOnlyList<SourceGrant>>? GrantsByRead { get; init; }
        public Exception? GrantReadFailure { get; init; }

        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            GrantReads++;
            if (GrantReadFailure is not null) throw GrantReadFailure;
            if (!string.Equals(workspaceId, WorkspaceId, StringComparison.Ordinal)) throw new WorkspacePersistenceException();
            if (GrantsByRead is { } sequence)
                return Task.FromResult(sequence[Math.Min(GrantReads - 1, sequence.Count - 1)]);
            return Task.FromResult(grants);
        }

    }
}
