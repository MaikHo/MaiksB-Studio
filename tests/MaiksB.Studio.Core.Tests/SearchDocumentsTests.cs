using MaiksB.Studio.Core.Search;

namespace MaiksB.Studio.Core.Tests;

public sealed class SearchDocumentsTests
{
    private readonly SearchDocuments _search = new();

    [Fact]
    public async Task ExecuteAsync_IntersectsAuthorizedScopeWithActiveGrantsBeforeQuery()
    {
        var port = new FakeIndex(["allowed", "other"], []);
        var outcome = await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed", "revoked"]);
        Assert.IsType<SearchSucceeded>(outcome);
        Assert.Equal(["allowed"], port.Scope);
        Assert.Equal("workspace", port.WorkspaceId);
        Assert.Equal("q", port.Query);
        Assert.Equal(20, port.Limit);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyScopeDoesNotCallAdapterOrBroadenSearch()
    {
        var port = new FakeIndex(["allowed"], []);
        var outcome = await _search.ExecuteAsync(port, "workspace", "q", 20, []);
        Assert.Empty(Assert.IsType<SearchSucceeded>(outcome).Hits);
        Assert.Equal(0, port.Calls);
    }

    [Theory]
    [InlineData("wrong-workspace", "allowed")]
    [InlineData("workspace", "outside-start-scope")]
    public async Task ExecuteAsync_DiscardsAdapterResponseOutsideWorkspaceOrScope(string workspace, string source)
    {
        var hit = new SearchHit(workspace, source, "note.md", "revision", "snippet");
        var port = new FakeIndex(["allowed"], [hit]);
        var outcome = await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]);
        Assert.IsType<SearchFailed>(outcome);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyAdapterResponseIsSuccessfulNoResults()
    {
        var outcome = await _search.ExecuteAsync(new FakeIndex(["allowed"], []), "workspace", "q", 20, ["allowed"]);
        Assert.Empty(Assert.IsType<SearchSucceeded>(outcome).Hits);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsRevisionBoundHitUnchanged()
    {
        var hit = new SearchHit("workspace", "allowed", "note.md", "revision", "snippet");
        var outcome = Assert.IsType<SearchSucceeded>(await _search.ExecuteAsync(
            new FakeIndex(["allowed"], [hit]), "workspace", "q", 20, ["allowed"]));
        Assert.Same(hit, Assert.Single(outcome.Hits));
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsCancellationAndExpectedFailureAsTypedOutcomes()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.IsType<SearchCancelled>(await _search.ExecuteAsync(new FakeIndex([], []), "workspace", "q", 20, ["allowed"], cancellation.Token));
        Assert.IsType<SearchFailed>(await _search.ExecuteAsync(new FakeIndex([], [], failOnGrantRead: true), "workspace", "q", 20, ["allowed"]));
        using var inFlightCancellation = new CancellationTokenSource();
        var pending = _search.ExecuteAsync(new FakeIndex(["allowed"], [], cancelDuringSearch: true),
            "workspace", "q", 20, ["allowed"], inFlightCancellation.Token);
        inFlightCancellation.Cancel();
        Assert.IsType<SearchCancelled>(await pending);
    }

    [Fact]
    public async Task ExecuteAsync_PropagatesUnexpectedAdapterFailure()
    {
        var port = new FakeIndex([], [], throwUnexpected: true);
        await Assert.ThrowsAsync<Exception>(() => _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));
    }

    private sealed class FakeIndex(IReadOnlyCollection<string> active, IReadOnlyList<SearchHit> hits,
        bool failOnGrantRead = false, bool throwUnexpected = false, bool cancelDuringSearch = false) : ISearchIndex
    {
        public string? WorkspaceId { get; private set; }
        public IReadOnlyCollection<string>? Scope { get; private set; }
        public string? Query { get; private set; }
        public int Limit { get; private set; }
        public int Calls { get; private set; }

        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            Calls++;
            WorkspaceId = workspaceId;
            if (throwUnexpected) throw new Exception("unexpected");
            if (failOnGrantRead) throw new InvalidOperationException("expected");
            return Task.FromResult(active);
        }

        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
        {
            Calls++;
            WorkspaceId = workspaceId;
            Query = query;
            Limit = limit;
            Scope = sourceScope;
            if (cancelDuringSearch) return CancelAsync(cancellationToken);
            return Task.FromResult(hits);
        }

        private static async Task<IReadOnlyList<SearchHit>> CancelAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }
    }
}
