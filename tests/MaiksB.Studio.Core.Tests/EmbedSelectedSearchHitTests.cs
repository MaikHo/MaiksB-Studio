using MaiksB.Studio.Core.Bookmarks;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class EmbedSelectedSearchHitTests
{
    private const string Workspace = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Source = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Root = "/synthetic/source";
    private const string Path = "notes/selected.md";
    private const string Content = "synthetic selected document";
    private static readonly SourceGrant Grant = new(Source, Root, true);

    [Fact]
    public async Task EmbedsOneSelectedRevisionWithExactProvenanceWithoutReturningText()
    {
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var provider = new StubProvider();
        var scanner = new MutableScanner(Content);
        var result = await UseCase(scanner, provider).ExecuteAsync(session, owner, Workspace,
            Hit(), [Grant], "synthetic-embedder", "fixture-revision-7");

        Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, result.Disposition);
        Assert.Equal((Workspace, Source, Path, DocumentRevision.Compute(Content)),
            (result.Identity?.WorkspaceId, result.Identity?.SourceId, result.Identity?.RelativePath, result.Identity?.Revision));
        Assert.Equal("synthetic-embedder", result.ModelId);
        Assert.Equal("fixture-revision-7", result.ModelRevision);
        Assert.Equal(3, result.Dimensions);
        Assert.Equal(new[] { 0f, 1f, 2f }, Assert.Single(result.Segments).Vector);
        Assert.Equal(1, provider.CallCount);
        Assert.Equal(2, scanner.Calls);
        Assert.Equal(4, session.GrantReads);
        Assert.DoesNotContain(Content, System.Text.Json.JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task InitiallyDeniedForeignOrStaleHitNeverCallsProvider()
    {
        var cases = new[]
        {
            (Hit(), Array.Empty<SourceGrant>(), Content, Workspace),
            (Hit(workspace: "cccccccccccccccccccccccccccccccc"), new[] { Grant }, Content, Workspace),
            (Hit(), new[] { Grant with { IsEnabled = false } }, Content, Workspace),
            (Hit(), new[] { Grant }, "changed synthetic document", Workspace)
        };
        foreach (var (hit, scope, content, workspace) in cases)
        {
            var session = new TestSession(Workspace, [Grant]);
            var provider = new StubProvider();
            var result = await UseCase(new MutableScanner(content), provider).ExecuteAsync(session,
                new TestOwner(session), workspace, hit, scope, "synthetic-embedder", "fixture-revision-7");
            Assert.NotEqual(EmbedSelectedSearchHitDisposition.Embedded, result.Disposition);
            Assert.Empty(result.Segments);
            Assert.Null(result.Identity);
            Assert.Equal(0, provider.CallCount);
        }
    }

    [Fact]
    public async Task OwnerWithoutExplicitRetirementEvidenceDoesNotCallProvider()
    {
        var session = new TestSession(Workspace, [Grant]);
        var provider = new StubProvider();

        var result = await UseCase(new MutableScanner(Content), provider).ExecuteAsync(session,
            new OwnerWithoutRetirementEvidence(session), Workspace, Hit(), [Grant],
            "synthetic-embedder", "fixture-revision-7");

        Assert.Equal(EmbedSelectedSearchHitDisposition.OwnerUnverified, result.Disposition);
        Assert.Empty(result.Segments);
        Assert.Null(result.Identity);
        Assert.Equal(0, provider.CallCount);
    }

    [Theory]
    [InlineData("grant")]
    [InlineData("revision")]
    [InlineData("cancellation")]
    public async Task LateProviderOutputIsDiscardedAfterScopeOrRevisionChange(string change)
    {
        using var cancellation = new CancellationTokenSource();
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var scanner = new MutableScanner(Content);
        var provider = new StubProvider(block: true);
        var task = UseCase(scanner, provider).ExecuteAsync(session, owner, Workspace, Hit(), [Grant],
            "synthetic-embedder", "fixture-revision-7",
            change == "cancellation" ? cancellation.Token : CancellationToken.None);
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        switch (change)
        {
            case "grant":
                session.SetGrant(Grant with { IsEnabled = false });
                break;
            case "revision":
                scanner.Content = "changed while the provider was pending";
                break;
            case "cancellation":
                cancellation.Cancel();
                break;
        }
        provider.Release.TrySetResult();

        var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(EmbedSelectedSearchHitDisposition.Embedded, result.Disposition);
        Assert.Empty(result.Segments);
        Assert.Null(result.Identity);
        Assert.Null(result.ModelId);
    }

    [Fact]
    public async Task OwnerRetirementWhileProviderIsPendingRejectsLateVectors()
    {
        var session = new TestSession(Workspace, [Grant]);
        var owner = new TestOwner(session);
        var provider = new StubProvider(block: true);
        var task = UseCase(new MutableScanner(Content), provider).ExecuteAsync(session, owner, Workspace, Hit(),
            [Grant], "synthetic-embedder", "fixture-revision-7");
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        owner.Retire();
        provider.Release.TrySetResult();

        var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(EmbedSelectedSearchHitDisposition.OwnerRetired, result.Disposition);
        Assert.Empty(result.Segments);
    }

    private static EmbedSelectedSearchHit UseCase(IMarkdownSourceScanner scanner, ILocalEmbeddingProvider provider) =>
        new(new OpenSearchHit(scanner), provider);

    private static SearchHit Hit(string? workspace = null) =>
        new(workspace ?? Workspace, Source, Path, DocumentRevision.Compute(Content), "synthetic snippet");

    private sealed class MutableScanner(string content) : IMarkdownSourceScanner
    {
        public string Content { get; set; } = content;
        public int Calls { get; private set; }
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken,
            IProgress<string>? inspectedEntries = null)
        {
            Calls++;
            return Task.FromResult(new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument(Path, Content)], SourcePath: Root));
        }
    }

    private sealed class StubProvider(bool block = false) : ILocalEmbeddingProvider
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount { get; private set; }
        public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            CallCount++;
            Started.TrySetResult();
            if (block) await Release.Task.ConfigureAwait(false); // Deliberately ignores cancellation.
            IReadOnlyList<IReadOnlyList<float>> vectors = request.Inputs
                .Select(_ => (IReadOnlyList<float>)new[] { 0f, 1f, 2f }).ToArray();
            return new EmbeddingModelResponse(request.ModelId, vectors);
        }
    }

    private sealed class TestSession(string id, IReadOnlyList<SourceGrant> grants) : IWorkspaceSession
    {
        private readonly object _gate = new();
        private IReadOnlyList<SourceGrant> _grants = grants;
        private int _grantReads;
        public string Id { get; } = id;
        public int GrantReads => Volatile.Read(ref _grantReads);
        public void SetGrant(SourceGrant grant) { lock (_gate) _grants = [grant]; }
        public Task<IReadOnlyList<SourceGrant>> GetSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(workspaceId, Id, StringComparison.Ordinal)) throw new SearchWorkspaceMismatchException();
            Interlocked.Increment(ref _grantReads);
            lock (_gate) return Task.FromResult(_grants);
        }
        public Task GrantSourceAsync(string workspaceId, string sourceId, string root, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task IndexCompleteSourceAsync(string workspaceId, string sourceId, MarkdownScanResult scan, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task<IReadOnlyCollection<string>> GetIndexedSourceIdsAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit, IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SearchHit>>([]);
        public Task DisableSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<SourceIndexCleanupDisposition> CleanupRevokedSourceAsync(string sourceId, CancellationToken cancellationToken = default) => Task.FromResult(SourceIndexCleanupDisposition.Completed);
        public Task<BookmarkSaveStatus> SaveBookmarkAsync(BookmarkReference reference, CancellationToken cancellationToken = default) => Task.FromResult(BookmarkSaveStatus.SourceNotAuthorized);
        public Task<IReadOnlyList<BookmarkReference>> ListBookmarksAsync(string workspaceId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BookmarkReference>>([]);
        public Task<bool> RemoveBookmarkAsync(string workspaceId, string sourceId, string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class TestOwner(IWorkspaceSession session) : IWorkspaceResources, IWorkspaceRetirementState
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed { get; private set; }
        public bool IsRetired { get; private set; }
        public void Retire() => IsRetired = true;
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => !IsRetired && !IsDisposed;
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() { Retire(); IsDisposed = true; }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class OwnerWithoutRetirementEvidence(IWorkspaceSession session) : IWorkspaceResources
    {
        public IWorkspaceSession Session { get; } = session;
        public IReadOnlyCollection<string> UnavailableSourceIds => Array.Empty<string>();
        public bool IsDisposed => false;
        public ISourceReconciler? GetReconciler(string sourceId) => null;
        public bool TryAddReconciler(SourceGrant grant) => true;
        public void Retire() { }
        public ValueTask StopAndDrainSourceAsync(string sourceId) => ValueTask.CompletedTask;
        public ValueTask StopWatchersAsync() => ValueTask.CompletedTask;
        public void Activate() { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
