using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class ReconcileSourceTests
{
    [Fact]
    public async Task MissingDisabledOrRootMismatchedGrantDoesNotScan()
    {
        foreach (var current in new SourceGrant?[]
                 {
                     null,
                     new("source", "/source", IsEnabled: false),
                     new("source", "/different", IsEnabled: true)
                 })
        {
            var scanner = new FakeScanner(Complete("/source"));
            var session = new FakeReconciliationSession("workspace", current is null ? [] : [current]);
            var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
                new SourceGrant("source", "/source", IsEnabled: true), TestContext.Current.CancellationToken);
            Assert.Equal(SourceReconciliationDisposition.NotAuthorized, result.Disposition);
            Assert.Equal(0, scanner.Calls);
            Assert.Equal(0, session.IndexCalls);
        }

        var selectedDisabledScanner = new FakeScanner(Complete("/source"));
        var selectedDisabledSession = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        var selectedDisabled = await new ReconcileSource(selectedDisabledScanner).ExecuteAsync(selectedDisabledSession,
            "workspace", new SourceGrant("source", "/source", IsEnabled: false), TestContext.Current.CancellationToken);
        Assert.Equal(SourceReconciliationDisposition.InvalidBinding, selectedDisabled.Disposition);
        Assert.Equal(0, selectedDisabledScanner.Calls);
        Assert.Equal(0, selectedDisabledSession.IndexCalls);
    }

    [Fact]
    public async Task WrongWorkspaceBindingDoesNotReadOrScan()
    {
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "other-workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);
        Assert.Equal(SourceReconciliationDisposition.InvalidBinding, result.Disposition);
        Assert.Equal(0, session.GrantReads);
        Assert.Equal(0, scanner.Calls);
    }

    [Fact]
    public async Task ExpectedGrantReadFailurePreventsScan()
    {
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)])
        {
            GrantReadFailure = new WorkspacePersistenceException()
        };
        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);
        Assert.Equal(SourceReconciliationDisposition.GrantUnavailable, result.Disposition);
        Assert.Equal(0, scanner.Calls);
        Assert.Equal(0, session.IndexCalls);
    }

    [Theory]
    [InlineData(ScanStatus.Incomplete)]
    [InlineData(ScanStatus.Unreachable)]
    [InlineData(ScanStatus.Excluded)]
    public async Task NonCompleteScansDoNotIndex(ScanStatus status)
    {
        var scanner = new FakeScanner(new MarkdownScanResult(status, [new("note.md", "partial")], SourcePath: "/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);
        Assert.Equal(SourceReconciliationDisposition.ScanRejected, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.Equal(0, session.IndexCalls);
    }

    [Fact]
    public async Task ForeignRootScanAndCancellationDoNotIndex()
    {
        var foreignScanner = new FakeScanner(Complete("/elsewhere"));
        var foreignSession = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        var foreign = await new ReconcileSource(foreignScanner).ExecuteAsync(foreignSession, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);
        Assert.Equal(SourceReconciliationDisposition.ScanRejected, foreign.Disposition);
        Assert.Equal(ScanStatus.Failed, foreign.Status);
        Assert.Equal(0, foreignSession.IndexCalls);

        using var cancellation = new CancellationTokenSource();
        var cancellationScanner = new FakeScanner(Complete("/source"), () => cancellation.Cancel());
        var cancellationSession = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        var cancelled = await new ReconcileSource(cancellationScanner).ExecuteAsync(cancellationSession, "workspace",
            new SourceGrant("source", "/source", true), cancellation.Token);
        Assert.Equal(SourceReconciliationDisposition.Cancelled, cancelled.Disposition);
        Assert.Equal(0, cancellationSession.IndexCalls);
    }

    [Fact]
    public async Task GrantDisabledOrMovedAfterScanDoesNotIndex()
    {
        foreach (var changed in new[]
                 {
                     new SourceGrant("source", "/source", IsEnabled: false),
                     new SourceGrant("source", "/moved", IsEnabled: true)
                 })
        {
            var scanner = new FakeScanner(Complete("/source"));
            var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
            scanner.AfterScan = () => session.SetGrants([changed]);
            await AssertNoIndexAfterScanChange(session, scanner);
        }
    }

    [Fact]
    public async Task ValidCompleteScanIsIndexedExactlyOnce()
    {
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);
        Assert.Equal(SourceReconciliationDisposition.Indexed, result.Disposition);
        Assert.Single(result.Documents);
        Assert.Equal(1, scanner.Calls);
        Assert.Equal(1, session.IndexCalls);
        Assert.Equal(3, session.GrantReads);
    }

    [Theory]
    [InlineData(false, "/source")]
    [InlineData(true, "/moved")]
    public async Task GrantRevokedOrMovedDuringIndexIsNotReportedAsIndexed(bool enabled, string root)
    {
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        session.AfterIndex = () => session.SetGrants([new("source", root, enabled)]);

        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);

        Assert.Equal(SourceReconciliationDisposition.NotAuthorized, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.Equal(3, session.GrantReads);
        Assert.Equal(1, session.IndexCalls);
    }

    [Fact]
    public async Task GrantReadFailureAfterIndexDoesNotConfirmIndex()
    {
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]);
        session.AfterIndex = () => session.GrantReadFailure = new WorkspacePersistenceException();

        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);

        Assert.Equal(SourceReconciliationDisposition.GrantUnavailable, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.Equal(3, session.GrantReads);
        Assert.Equal(1, session.IndexCalls);
    }

    [Fact]
    public async Task CancellationAfterIndexDoesNotConfirmPreview()
    {
        using var cancellation = new CancellationTokenSource();
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)])
        {
            AfterIndex = cancellation.Cancel
        };

        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), cancellation.Token);

        Assert.Equal(SourceReconciliationDisposition.Cancelled, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.Equal(2, session.GrantReads);
        Assert.Equal(1, session.IndexCalls);
    }

    [Fact]
    public async Task ExpectedAndUnexpectedIndexFailuresRemainDistinct()
    {
        foreach (var (error, expected) in new (Exception, SourceReconciliationDisposition)[]
                 {
                     (new SourceIndexUnavailableException(), SourceReconciliationDisposition.IndexUnavailable),
                     (new WorkspaceOwnerRetiredException(), SourceReconciliationDisposition.OwnerRetired),
                     (new InvalidOperationException("synthetic defect"), SourceReconciliationDisposition.IndexFailed)
                 })
        {
            var scanner = new FakeScanner(Complete("/source"));
            var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)]) { IndexFailure = error };
            var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
                new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);
            Assert.Equal(expected, result.Disposition);
            Assert.Empty(result.Documents);
            Assert.Equal(1, scanner.Calls);
            Assert.Equal(1, session.IndexCalls);
        }
    }

    [Fact]
    public async Task RetiredOwnerAfterHeldScanReturnsTypedDispositionWithoutDocuments()
    {
        var scanner = new FakeScanner(Complete("/source"));
        var session = new FakeReconciliationSession("workspace", [new("source", "/source", true)])
        {
            IndexFailure = new WorkspaceOwnerRetiredException()
        };

        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true), TestContext.Current.CancellationToken);

        Assert.Equal(SourceReconciliationDisposition.OwnerRetired, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.Equal(1, scanner.Calls);
        Assert.Equal(1, session.IndexCalls);
        Assert.Equal(2, session.GrantReads);
    }

    private static async Task AssertNoIndexAfterScanChange(FakeReconciliationSession session, FakeScanner scanner)
    {
        var result = await new ReconcileSource(scanner).ExecuteAsync(session, "workspace",
            new SourceGrant("source", "/source", true));
        Assert.Equal(SourceReconciliationDisposition.NotAuthorized, result.Disposition);
        Assert.Equal(1, scanner.Calls);
        Assert.Equal(0, session.IndexCalls);
    }

    private static MarkdownScanResult Complete(string root) => new(ScanStatus.Complete,
        [new MarkdownDocument("note.md", "complete")], SourcePath: root);

    private sealed class FakeScanner(MarkdownScanResult result, Action? afterScan = null) : IMarkdownSourceScanner
    {
        public int Calls { get; private set; }
        public Action? AfterScan { get; set; } = afterScan;
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Calls++;
            AfterScan?.Invoke();
            return Task.FromResult(result);
        }
    }

    private sealed class FakeReconciliationSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceReconciliationSession
    {
        private IReadOnlyList<SourceGrant> _grants = grants;
        public string WorkspaceId { get; } = id;
        public int GrantReads { get; private set; }
        public int IndexCalls { get; private set; }
        public Exception? GrantReadFailure { get; set; }
        public Exception? IndexFailure { get; init; }
        public Action? AfterIndex { get; set; }
        public void SetGrants(IReadOnlyList<SourceGrant> value) => _grants = value;
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            GrantReads++;
            if (workspaceId != WorkspaceId) throw new WorkspacePersistenceException();
            if (GrantReadFailure is not null) throw GrantReadFailure;
            return Task.FromResult(_grants);
        }
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken)
        {
            IndexCalls++;
            if (IndexFailure is not null) throw IndexFailure;
            AfterIndex?.Invoke();
            return Task.CompletedTask;
        }
    }
}
