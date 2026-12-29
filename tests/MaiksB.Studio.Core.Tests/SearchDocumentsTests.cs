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

    [Fact]
    public async Task ExecuteAsync_EmptyActiveGrantIntersectionSucceedsWithoutSearch()
    {
        var port = new FakeIndex([], []);

        var outcome = Assert.IsType<SearchSucceeded>(await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));

        Assert.Empty(outcome.Hits);
        Assert.Equal(1, port.GrantReads);
        Assert.Equal(0, port.SearchCalls);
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
    public async Task ExecuteAsync_AdapterCannotMutateTheAuthorizationSnapshot()
    {
        var outcome = await _search.ExecuteAsync(
            new FakeIndex(["allowed", "outside"], [new SearchHit("workspace", "outside", "note.md", "r", "s")], mutateScope: true),
            "workspace", "q", 20, new List<string> { "allowed" });

        Assert.IsType<SearchFailed>(outcome);
    }

    [Fact]
    public async Task ExecuteAsync_SnapshotsMutableAdapterResultsBeforeFinalGrantRead()
    {
        var hits = new List<SearchHit> { new("workspace", "allowed", "note.md", "revision", "snippet") };
        var port = new FakeIndex(["allowed"], hits, activeSourcesByRead: read =>
        {
            if (read == 2) hits.Add(new SearchHit("foreign-workspace", "allowed", "late.md", "r2", "late"));
            return ["allowed"];
        });

        var outcome = Assert.IsType<SearchSucceeded>(await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));

        Assert.Equal(["note.md"], outcome.Hits.Select(hit => hit.RelativePath));
    }

    [Fact]
    public async Task ExecuteAsync_RevalidatesGrantsAfterAdapterAndFiltersRevokedHit()
    {
        var hit = new SearchHit("workspace", "allowed", "note.md", "revision", "snippet");
        var port = new FakeIndex(["allowed"], [hit], activeSourcesByRead: read => read == 1 ? ["allowed"] : []);

        var outcome = Assert.IsType<SearchSucceeded>(await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));

        Assert.Empty(outcome.Hits);
        Assert.Equal(2, port.GrantReads);
        Assert.Equal(1, port.SearchCalls);
    }

    [Fact]
    public async Task ExecuteAsync_DropsChangedGenerationButKeepsIndependentUnchangedSource()
    {
        var changed = new SearchHit("workspace", "changed", "old.md", "old", "old");
        var stable = new SearchHit("workspace", "stable", "stable.md", "stable", "stable");
        var port = new FakeIndex(["changed", "stable"], [changed, stable],
            versionsByRead: read => [new("changed", read), new("stable", 7)]);
        var outcome = Assert.IsType<SearchSucceeded>(await _search.ExecuteAsync(port, "workspace", "q", 20,
            ["changed", "stable"]));
        Assert.Same(stable, Assert.Single(outcome.Hits));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_RejectsAmbiguousOrInvalidGrantSnapshot(bool initial)
    {
        var hit = new SearchHit("workspace", "allowed", "note.md", "revision", "snippet");
        var port = new FakeIndex(["allowed"], [hit], versionsByRead: read =>
            (read == 1) == initial ? [new("allowed", 0), new("allowed", 1)] : [new("allowed", 0)]);
        Assert.IsType<SearchFailed>(await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));
        Assert.Equal(initial ? 0 : 1, port.SearchCalls);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsNegativeGeneration()
    {
        var port = new FakeIndex(["allowed"], [], versionsByRead: _ => [new("allowed", -1)]);
        Assert.IsType<SearchFailed>(await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));
        Assert.Equal(0, port.SearchCalls);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAfterGrantReadWinsOverEmptyScope()
    {
        using var cancellation = new CancellationTokenSource();
        var port = new FakeIndex([], [], activeSourcesByRead: _ =>
        {
            cancellation.Cancel();
            return [];
        });

        var outcome = await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"], cancellation.Token);

        Assert.IsType<SearchCancelled>(outcome);
        Assert.Equal(0, port.SearchCalls);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAfterFinalGrantRevalidationIsTypedCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var hit = new SearchHit("workspace", "allowed", "note.md", "revision", "snippet");
        var port = new FakeIndex(["allowed"], [hit], activeSourcesByRead: read =>
        {
            if (read == 2) cancellation.Cancel();
            return ["allowed"];
        });

        var outcome = await _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"], cancellation.Token);

        Assert.IsType<SearchCancelled>(outcome);
        Assert.Equal(2, port.GrantReads);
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
    public async Task ExecuteAsync_BoundsFaultyAdapterResponseToRequestedLimit()
    {
        var hits = Enumerable.Range(0, 3)
            .Select(index => new SearchHit("workspace", "allowed", $"{index}.md", $"rev-{index}", "snippet")).ToArray();
        var outcome = Assert.IsType<SearchSucceeded>(await _search.ExecuteAsync(
            new FakeIndex(["allowed"], hits), "workspace", "q", 1, ["allowed"]));

        Assert.Same(hits[0], Assert.Single(outcome.Hits));
    }

    [Theory]
    [InlineData("bad*")]
    [InlineData("one two three four five six seven eight nine")]
    public async Task ExecuteAsync_ValidatesQueryEvenWhenHostScopeIsEmpty(string query)
    {
        var outcome = await _search.ExecuteAsync(new FakeIndex([], []), "workspace", query, 20, []);
        Assert.IsType<SearchFailed>(outcome);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task ExecuteAsync_ValidatesLimitEvenWhenHostScopeIsEmpty(int limit)
    {
        var outcome = await _search.ExecuteAsync(new FakeIndex([], []), "workspace", "valid", limit, []);
        Assert.IsType<SearchFailed>(outcome);
    }

    [Fact]
    public async Task ExecuteAsync_AcceptsExistingQueryAndLimitBoundariesWithEmptyScope()
    {
        var query = new string('a', 128);
        var outcome = await _search.ExecuteAsync(new FakeIndex([], []), "workspace", query, 50, []);
        Assert.Empty(Assert.IsType<SearchSucceeded>(outcome).Hits);

        var eightTerms = await _search.ExecuteAsync(new FakeIndex([], []), "workspace",
            "one two three four five six seven eight", 1, []);
        Assert.Empty(Assert.IsType<SearchSucceeded>(eightTerms).Hits);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsQueryLongerThanExistingBoundaryWithEmptyScope()
    {
        var outcome = await _search.ExecuteAsync(new FakeIndex([], []), "workspace", new string('a', 129), 20, []);
        Assert.IsType<SearchFailed>(outcome);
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

    [Fact]
    public async Task ExecuteAsync_DoesNotClassifyAdapterInvalidOperationAsExpectedFailure()
    {
        var port = new FakeIndex(["allowed"], [], exceptionToThrow: new InvalidOperationException("synthetic adapter defect"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _search.ExecuteAsync(port, "workspace", "q", 20, ["allowed"]));
    }

    [Fact]
    public async Task ExecuteAsync_MapsWorkspaceBindingRejectionToTypedExpectedFailure()
    {
        var outcome = await _search.ExecuteAsync(new FakeIndex([], [], failOnGrantRead: true), "workspace", "q", 20, ["allowed"]);

        Assert.IsType<SearchFailed>(outcome);
    }

    private sealed class FakeIndex(IReadOnlyCollection<string> active, IReadOnlyList<SearchHit> hits,
        bool failOnGrantRead = false, bool throwUnexpected = false, bool cancelDuringSearch = false,
        Func<int, IReadOnlyCollection<string>>? activeSourcesByRead = null, bool mutateScope = false,
        Exception? exceptionToThrow = null, Func<int, IReadOnlyCollection<SearchGrantVersion>>? versionsByRead = null) : ISearchIndex
    {
        public string? WorkspaceId { get; private set; }
        public IReadOnlyCollection<string>? Scope { get; private set; }
        public string? Query { get; private set; }
        public int Limit { get; private set; }
        public int Calls { get; private set; }
        public int GrantReads { get; private set; }
        public int SearchCalls { get; private set; }

        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            Calls++;
            GrantReads++;
            WorkspaceId = workspaceId;
            if (throwUnexpected) throw new Exception("unexpected");
            if (exceptionToThrow is not null) throw exceptionToThrow;
            if (failOnGrantRead) throw new SearchWorkspaceMismatchException();
            return Task.FromResult(activeSourcesByRead?.Invoke(GrantReads) ?? active);
        }

        public async Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId,
            CancellationToken cancellationToken) =>
            await ReadVersionsAsync(workspaceId, cancellationToken);

        private async Task<IReadOnlyCollection<SearchGrantVersion>> ReadVersionsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            var ids = await GetEnabledSourceIdsAsync(workspaceId, cancellationToken);
            return versionsByRead?.Invoke(GrantReads) ?? ids.Select(id => new SearchGrantVersion(id, 0)).ToArray();
        }

        public Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
        {
            Calls++;
            SearchCalls++;
            WorkspaceId = workspaceId;
            Query = query;
            Limit = limit;
            Scope = sourceScope;
            if (mutateScope && sourceScope is ICollection<string> mutableScope)
            {
                try { mutableScope.Clear(); mutableScope.Add("outside"); }
                catch (NotSupportedException) { }
            }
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
