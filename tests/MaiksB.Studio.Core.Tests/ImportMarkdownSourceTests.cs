using MaiksB.Studio.Core.Sources;

namespace MaiksB.Studio.Core.Tests;

public sealed class ImportMarkdownSourceTests
{
    [Fact]
    public async Task ExecuteAsync_CompleteScanCommitsGrantBeforeIndex()
    {
        var events = new List<string>();
        var source = new ImportMarkdownSource(new FakeScanner(Complete("/source"), events));
        var grants = new FakeGrants(events);
        var index = new FakeIndexer(events);

        var result = await source.ExecuteAsync("workspace", "/workspace", "/source", grants, index, TestContext.Current.CancellationToken);

        Assert.Equal(["read-grants", "scan", "read-grants", "grant", "index"], events);
        Assert.Equal(SourceImportDisposition.GrantCommittedIndexed, result.Disposition);
        Assert.Equal("workspace", grants.WorkspaceId);
        Assert.Equal("workspace", index.WorkspaceId);
    }

    [Theory]
    [InlineData(ScanStatus.Incomplete)]
    [InlineData(ScanStatus.Unreachable)]
    [InlineData(ScanStatus.Failed)]
    [InlineData(ScanStatus.Cancelled)]
    public async Task ExecuteAsync_NonCompleteScanPersistsNothing(ScanStatus status)
    {
        var events = new List<string>();
        var partial = new MarkdownScanResult(status, [new("partial.md", "partial")], "safe", "/source");
        var result = await new ImportMarkdownSource(new FakeScanner(partial, events)).ExecuteAsync(
            "workspace", "/workspace", "/source", new FakeGrants(events), new FakeIndexer(events), TestContext.Current.CancellationToken);

        Assert.DoesNotContain("grant", events);
        Assert.Empty(result.Documents);
        Assert.Equal(SourceImportDisposition.ScanRejected, result.Disposition);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationBeforeGrantNeverCallsIndex()
    {
        using var cancellation = new CancellationTokenSource();
        var events = new List<string>();
        var grants = new FakeGrants(events, onGrant: () => cancellation.Cancel());
        var index = new FakeIndexer(events);

        var result = await new ImportMarkdownSource(new FakeScanner(Complete("/source"), events)).ExecuteAsync(
            "workspace", "/workspace", "/source", grants, index, cancellation.Token);

        Assert.Equal(SourceImportDisposition.CancelledBeforeGrant, result.Disposition);
        Assert.Contains("grant", events);
        Assert.Empty(grants.Grants);
        Assert.DoesNotContain("index", events);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAfterConfirmedGrantDoesNotCallIndexerOrClaimRollback()
    {
        using var cancellation = new CancellationTokenSource();
        var events = new List<string>();
        var grants = new FakeGrants(events, afterGrant: cancellation.Cancel);
        var result = await new ImportMarkdownSource(new FakeScanner(Complete("/source"), events)).ExecuteAsync(
            "workspace", "/workspace", "/source", grants, new FakeIndexer(events), cancellation.Token);

        Assert.Equal(SourceImportDisposition.GrantCommittedIndexPending, result.Disposition);
        Assert.Single(grants.Grants, grant => grant.IsEnabled);
        Assert.Empty(result.Documents);
        Assert.DoesNotContain("index", events);
    }

    [Fact]
    public async Task ExecuteAsync_NonCooperativeCompleteScanAfterCancellationCannotPreviewOrGrant()
    {
        using var cancellation = new CancellationTokenSource();
        var events = new List<string>();
        var result = await new ImportMarkdownSource(new FakeScanner(Complete("/source"), events, cancellation.Cancel))
            .ExecuteAsync("workspace", "/workspace", "/source", new FakeGrants(events), new FakeIndexer(events), cancellation.Token);

        Assert.Equal(SourceImportDisposition.CancelledBeforeGrant, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.DoesNotContain("grant", events);
        Assert.DoesNotContain("index", events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/another-root")]
    public async Task ExecuteAsync_CompleteScanMustBeBoundToSelectedRoot(string? scanRoot)
    {
        var events = new List<string>();
        var scan = new MarkdownScanResult(ScanStatus.Complete, [new("foreign.md", "synthetic")], SourcePath: scanRoot);
        var result = await new ImportMarkdownSource(new FakeScanner(scan, events)).ExecuteAsync(
            "workspace", "/workspace", "/source", new FakeGrants(events), new FakeIndexer(events), TestContext.Current.CancellationToken);

        Assert.Equal(SourceImportDisposition.ScanRejected, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.DoesNotContain("grant", events);
        Assert.DoesNotContain("index", events);
    }

    [Fact]
    public async Task ExecuteAsync_PreviewAlsoRejectsForeignScanBinding()
    {
        var events = new List<string>();
        var result = await new ImportMarkdownSource(new FakeScanner(
            new MarkdownScanResult(ScanStatus.Complete, [new("foreign.md", "synthetic")], SourcePath: "/other"), events))
            .ExecuteAsync(null, null, "/source", null, null, TestContext.Current.CancellationToken);
        Assert.Equal(SourceImportDisposition.ScanRejected, result.Disposition);
        Assert.Empty(result.Documents);
    }

    [Fact]
    public async Task ExecuteAsync_RechecksGrantOverlapAfterScanBeforeAuthorization()
    {
        var events = new List<string>();
        var grants = new FakeGrants(events);
        var scanner = new FakeScanner(Complete("/source/child"), events, () => grants.Grants.Add(new("late", "/source", true)));
        var result = await new ImportMarkdownSource(scanner).ExecuteAsync(
            "workspace", "/workspace", "/source/child", grants, new FakeIndexer(events), TestContext.Current.CancellationToken);

        Assert.Equal(SourceImportDisposition.OverlapRejected, result.Disposition);
        Assert.DoesNotContain("grant", events);
        Assert.DoesNotContain("index", events);
        Assert.Equal(["read-grants", "scan", "read-grants"], events);
    }

    [Fact]
    public async Task ExecuteAsync_UnexpectedIndexerDefectIsNotReportedAsRoutineRetry()
    {
        var events = new List<string>();
        var grants = new FakeGrants(events);
        var index = new FakeIndexer(events, unexpected: true);
        var result = await new ImportMarkdownSource(new FakeScanner(Complete("/source"), events)).ExecuteAsync(
            "workspace", "/workspace", "/source", grants, index, TestContext.Current.CancellationToken);

        Assert.Single(grants.Grants, grant => grant.IsEnabled);
        Assert.Equal(SourceImportDisposition.GrantCommittedIndexUnexpectedFailure, result.Disposition);
        Assert.Empty(result.Documents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_IndexFailureOrCancellationKeepsCommittedGrantAndIsRetryable(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var events = new List<string>();
        var grants = new FakeGrants(events);
        var index = new FakeIndexer(events, fail: !cancel, cancel: cancel ? cancellation : null);
        var source = new ImportMarkdownSource(new FakeScanner(Complete("/source"), events));

        var result = await source.ExecuteAsync("workspace", "/workspace", "/source", grants, index, cancellation.Token);

        Assert.Equal(SourceImportDisposition.GrantCommittedIndexPending, result.Disposition);
        Assert.Empty(result.Documents);
        Assert.Single(grants.Grants, grant => grant.IsEnabled);
        Assert.Equal(["read-grants", "scan", "read-grants", "grant", "index"], events);

        index.Fail = false;
        var retry = await source.ExecuteAsync("workspace", "/workspace", "/source", grants, index, TestContext.Current.CancellationToken);
        Assert.Equal(SourceImportDisposition.AlreadyGrantedIndexed, retry.Disposition);
        Assert.Equal("index", events[^1]);
    }

    [Fact]
    public async Task ExecuteAsync_NoWorkspaceIsReadOnlyPreview()
    {
        var events = new List<string>();
        var docs = Complete("/source").Documents;
        var result = await new ImportMarkdownSource(new FakeScanner(Complete("/source"), events)).ExecuteAsync(
            null, null, "/source", null, null, TestContext.Current.CancellationToken);

        Assert.Equal(SourceImportDisposition.Preview, result.Disposition);
        Assert.Equal(docs, result.Documents);
        Assert.Equal(["scan"], events);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsWorkspaceAndSourceOverlapAndAllowsExactDuplicate()
    {
        var events = new List<string>();
        var source = new ImportMarkdownSource(new FakeScanner(Complete("/workspace/source"), events));
        var grants = new FakeGrants(events, [new("existing", "/other", true)]);
        var index = new FakeIndexer(events);
        var workspaceOverlap = await source.ExecuteAsync("workspace", "/workspace", "/workspace/source", grants, index, TestContext.Current.CancellationToken);
        Assert.Equal(SourceImportDisposition.OverlapRejected, workspaceOverlap.Disposition);
        Assert.DoesNotContain("scan", events);

        grants.Grants.Clear();
        grants.Grants.Add(new("other", "/shared", true));
        var sourceOverlap = await source.ExecuteAsync("workspace", "/unrelated-workspace", "/shared/child", grants, index, TestContext.Current.CancellationToken);
        Assert.Equal(SourceImportDisposition.OverlapRejected, sourceOverlap.Disposition);
        Assert.DoesNotContain("scan", events);

        grants.Grants.Clear();
        grants.Grants.Add(new("existing", "/workspace/source", true));
        var duplicate = await source.ExecuteAsync("workspace", "/unrelated-workspace", "/workspace/source", grants, index, TestContext.Current.CancellationToken);
        Assert.Equal(SourceImportDisposition.AlreadyGrantedIndexed, duplicate.Disposition);
        Assert.DoesNotContain("grant", events);
    }

    [Fact]
    public async Task ExecuteAsync_RevokedGrantReusesIdentityAndDoesNotBroadenWorkspace()
    {
        var events = new List<string>();
        var grants = new FakeGrants(events, [new("prior", "/source", false)]);
        var index = new FakeIndexer(events);
        var result = await new ImportMarkdownSource(new FakeScanner(Complete("/source"), events)).ExecuteAsync(
            "chosen-workspace", "/workspace", "/source", grants, index, TestContext.Current.CancellationToken);

        Assert.Equal("prior", result.SourceId);
        Assert.Equal("chosen-workspace", grants.WorkspaceId);
        Assert.Equal(SourceImportDisposition.GrantCommittedIndexed, result.Disposition);
    }

    [Fact]
    public void SourcePathRules_UsesDirectoryBoundariesAndConservativeIdentity()
    {
        Assert.True(SourcePathRules.Overlaps("/a", "/a/b"));
        Assert.False(SourcePathRules.Overlaps("/a", "/ab"));
        Assert.True(SourcePathRules.SamePath("/a/.", "/a"));
        Assert.False(SourcePathRules.SamePath("/Source", "/source"));

        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "MaiksB", "Source"));
        var normalized = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "MaiksB", "folder", "..", "Source"));
        var caseVariant = root.ToUpperInvariant();
        var insensitiveHostPolicy = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        Assert.True(SourcePathRules.SamePath(root, normalized));
        Assert.False(SourcePathRules.SamePath(root, caseVariant));
        Assert.Equal(insensitiveHostPolicy, SourcePathRules.Overlaps(root, Path.Combine(caseVariant, "child")));
        Assert.False(SourcePathRules.Overlaps(root, root.ToUpperInvariant() + "-suffix"));
    }

    [Fact]
    public async Task ExecuteAsync_CaseVariantActiveScopeIsExcludedBeforeScanByHostPolicy()
    {
        var events = new List<string>();
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "MaiksB", "Source"));
        var selected = root.ToUpperInvariant();
        var grants = new FakeGrants(events, [new("existing", root, true)]);
        var result = await new ImportMarkdownSource(new FakeScanner(Complete(selected), events)).ExecuteAsync(
            "workspace", Path.Combine(Path.GetTempPath(), "OtherWorkspace"), selected, grants, new FakeIndexer(events), TestContext.Current.CancellationToken);

        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Assert.Equal(SourceImportDisposition.OverlapRejected, result.Disposition);
            Assert.DoesNotContain("scan", events);
        }
        else
        {
            Assert.Equal(SourceImportDisposition.GrantCommittedIndexed, result.Disposition);
            Assert.Contains("scan", events);
        }
    }

    [Fact]
    public async Task ExecuteAsync_CaseVariantWorkspaceScopeIsExcludedBeforeScanByHostPolicy()
    {
        var events = new List<string>();
        var workspaceRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "MaiksB", "Workspace"));
        var selected = Path.Combine(workspaceRoot.ToUpperInvariant(), "source");
        var result = await new ImportMarkdownSource(new FakeScanner(Complete(selected), events)).ExecuteAsync(
            "workspace", workspaceRoot, selected, new FakeGrants(events), new FakeIndexer(events), TestContext.Current.CancellationToken);

        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Assert.Equal(SourceImportDisposition.OverlapRejected, result.Disposition);
            Assert.DoesNotContain("scan", events);
        }
        else
        {
            Assert.Equal(SourceImportDisposition.GrantCommittedIndexed, result.Disposition);
            Assert.Contains("scan", events);
        }
    }

    private static MarkdownScanResult Complete(string root) => new(ScanStatus.Complete,
        [new("note.md", "content")], SourcePath: Path.GetFullPath(root));

    private sealed class FakeScanner(MarkdownScanResult result, List<string> events, Action? onScan = null) : IMarkdownSourceScanner
    {
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            events.Add("scan");
            onScan?.Invoke();
            return Task.FromResult(result);
        }
    }

    private sealed class FakeGrants(List<string> events, List<SourceGrant>? seeded = null,
        Action? onRead = null, Action? onGrant = null, Action? afterGrant = null) : ISourceGrantStore
    {
        public List<SourceGrant> Grants { get; } = seeded ?? [];
        public string? WorkspaceId { get; private set; }
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            WorkspaceId = workspaceId;
            events.Add("read-grants");
            onRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<SourceGrant>>(Grants.ToArray());
        }
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken)
        {
            WorkspaceId = workspaceId;
            events.Add("grant");
            onGrant?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            var previous = Grants.FindIndex(grant => grant.SourceId == sourceId);
            var next = new SourceGrant(sourceId, root, true);
            if (previous >= 0) Grants[previous] = next;
            else Grants.Add(next);
            afterGrant?.Invoke();
            return Task.CompletedTask;
        }
    }

    private sealed class FakeIndexer(List<string> events, bool fail = false, CancellationTokenSource? cancel = null,
        bool unexpected = false) : ISourceIndexer
    {
        public string? WorkspaceId { get; private set; }
        public bool Fail { get; set; } = fail;
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan,
            CancellationToken cancellationToken)
        {
            WorkspaceId = workspaceId;
            events.Add("index");
            cancel?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail) throw new IOException("synthetic failure");
            if (unexpected) throw new NullReferenceException("synthetic defect");
            return Task.CompletedTask;
        }
    }
}
