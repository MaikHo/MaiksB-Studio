using MaiksB.Studio.Core.Search;

namespace MaiksB.Studio.Core.Tests;

public sealed class SearchDocumentsTests
{
    [Fact]
    public async Task ExecuteAsync_PassesBoundedQueryScopeAndCancellationToPort()
    {
        var hit = new SearchHit("workspace", "source", "note.md", "revision", "[needle]");
        var port = new FakeSearchIndex([hit]);
        using var cancellation = new CancellationTokenSource();
        var service = new SearchDocuments();
        string[] scope = ["source"];

        var results = await service.ExecuteAsync(port, "needle", 20, scope, cancellation.Token);

        Assert.Same(port.Results, results);
        Assert.Equal("needle", port.Query);
        Assert.Equal(20, port.Limit);
        Assert.Same(scope, port.Scope);
        Assert.Equal(cancellation.Token, port.CancellationToken);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsMissingPortOrScopeBeforeInvocation()
    {
        var service = new SearchDocuments();
        var port = new FakeSearchIndex([]);

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.ExecuteAsync(null!, "q", 20, []));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.ExecuteAsync(port, "q", 20, null!));
        Assert.Null(port.Query);
    }

    private sealed class FakeSearchIndex(IReadOnlyList<SearchHit> results) : ISearchIndex
    {
        public string? Query { get; private set; }
        public int Limit { get; private set; }
        public IReadOnlyCollection<string>? Scope { get; private set; }
        public CancellationToken CancellationToken { get; private set; }
        public IReadOnlyList<SearchHit> Results { get; } = results;

        public Task<IReadOnlyList<SearchHit>> SearchAsync(string query, int limit = 20,
            CancellationToken cancellationToken = default, IReadOnlyCollection<string>? sourceScope = null)
        {
            Query = query;
            Limit = limit;
            Scope = sourceScope;
            CancellationToken = cancellationToken;
            return Task.FromResult(Results);
        }
    }
}
