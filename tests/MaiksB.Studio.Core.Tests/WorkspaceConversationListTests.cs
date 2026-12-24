using MaiksB.Studio.Core.Conversations;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class WorkspaceConversationListTests
{
    [Theory]
    [InlineData("duplicate")]
    [InlineData("out-of-order")]
    [InlineData("cursor")]
    [InlineData("too-many")]
    [InlineData("invalid-id")]
    [InlineData("invalid-count")]
    [InlineData("non-utc")]
    public async Task InvalidPageNeverExposesMetadata(string scenario)
    {
        var workspace = WorkspaceId.Create();
        var rows = new List<ConversationListEntry> { Entry(1), Entry(2) };
        string? next = null;
        switch (scenario)
        {
            case "duplicate": rows[1] = rows[0]; break;
            case "out-of-order": rows.Reverse(); break;
            case "cursor": next = Id(2); break;
            case "too-many": rows = Enumerable.Range(1, 51).Select(Entry).ToList(); break;
            case "invalid-id": rows[1] = rows[1] with { Id = "bad-id" }; break;
            case "invalid-count": rows[1] = rows[1] with { MessageCount = 3 }; break;
            case "non-utc": rows[1] = rows[1] with { CreatedAtUtc = DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(1)) }; break;
        }
        var store = new Store(workspace.Value, new(ConversationListStatus.Completed, rows, next));
        var result = await new ListWorkspaceConversations().ExecuteAsync(workspace, store, null);
        Assert.Equal(ConversationListStatus.Invalid, result.Status);
        Assert.Empty(result.Entries);
        Assert.Null(result.NextCursor);
        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task WrongWorkspaceAndNoncanonicalCursorNeverReadStore()
    {
        var workspace = WorkspaceId.Create();
        var store = new Store(workspace.Value, new(ConversationListStatus.Completed, [], null));
        var service = new ListWorkspaceConversations();
        Assert.Equal(ConversationListStatus.WorkspaceMismatch,
            (await service.ExecuteAsync(WorkspaceId.Create(), store, null)).Status);
        Assert.Equal(ConversationListStatus.Invalid,
            (await service.ExecuteAsync(workspace, store, "invalid")).Status);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ExecuteAsync(workspace, store, null, cancelled.Token));
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task ValidMetadataIsCopiedAndCursorIsOpaqueStableId()
    {
        var workspace = WorkspaceId.Create();
        var entries = Enumerable.Range(2, 50).Select(Entry).ToList();
        var store = new Store(workspace.Value, new(ConversationListStatus.Completed, entries, Id(51)));
        var result = await new ListWorkspaceConversations().ExecuteAsync(workspace, store, Id(1));
        Assert.Equal(ConversationListStatus.Completed, result.Status);
        Assert.Equal(Id(51), result.NextCursor);
        Assert.Equal(Id(1), store.After);
        entries.Clear();
        Assert.Equal(50, result.Entries.Count);
    }

    private static string Id(int n) => n.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);
    private static ConversationListEntry Entry(int n) => new(Id(n), DateTimeOffset.UnixEpoch, 2);
    private sealed class Store(string workspaceId, ConversationListPage page) : IWorkspaceConversationListStore
    {
        public string WorkspaceId => workspaceId;
        public int Calls { get; private set; }
        public string? After { get; private set; }
        public Task<ConversationListPage> ListConversationsAsync(string? afterId, CancellationToken cancellationToken)
        {
            Calls++;
            After = afterId;
            return Task.FromResult(page);
        }
    }
}
