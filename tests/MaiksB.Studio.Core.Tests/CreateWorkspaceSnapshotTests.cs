using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class CreateWorkspaceSnapshotTests
{
    [Fact]
    public async Task WrongSelectedWorkspaceNeverCallsSnapshotPort()
    {
        var selected = WorkspaceId.Create();
        var store = new FakeSnapshotStore(WorkspaceId.Create().Value);

        var result = await new CreateWorkspaceSnapshot().ExecuteAsync(selected, store, "/chosen/backup.sqlite", TestContext.Current.CancellationToken);

        Assert.Equal(WorkspaceSnapshotStatus.WorkspaceMismatch, result.Status);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task BoundWorkspacePassesOnlyExplicitDestinationAndCancellationToPort()
    {
        var selected = WorkspaceId.Create();
        using var cancellation = new CancellationTokenSource();
        var store = new FakeSnapshotStore(selected.Value);

        var result = await new CreateWorkspaceSnapshot().ExecuteAsync(selected, store,
            "/user-selected/backup.sqlite", cancellation.Token);

        Assert.Equal(WorkspaceSnapshotStatus.Created, result.Status);
        Assert.Equal(selected.Value, store.RequestedWorkspaceId);
        Assert.Equal("/user-selected/backup.sqlite", store.DestinationPath);
        Assert.Equal(cancellation.Token, store.CancellationToken);
        Assert.Equal(1, store.Calls);
    }

    private sealed class FakeSnapshotStore(string workspaceId) : IWorkspaceSnapshotStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public int Calls { get; private set; }
        public string? RequestedWorkspaceId { get; private set; }
        public string? DestinationPath { get; private set; }
        public CancellationToken CancellationToken { get; private set; }

        public Task<WorkspaceSnapshotResult> CreateSnapshotAsync(string requestedWorkspaceId,
            string destinationPath, CancellationToken cancellationToken)
        {
            Calls++;
            RequestedWorkspaceId = requestedWorkspaceId;
            DestinationPath = destinationPath;
            CancellationToken = cancellationToken;
            return Task.FromResult(new WorkspaceSnapshotResult(WorkspaceSnapshotStatus.Created));
        }
    }
}
