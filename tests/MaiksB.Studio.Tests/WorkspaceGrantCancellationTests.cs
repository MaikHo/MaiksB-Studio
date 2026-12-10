using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceGrantCancellationTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EnableGrant_CancellationDuringOpenLeavesGrantDisabled()
    {
        var root = Path.Combine(Path.GetTempPath(), "maiksb-workspace-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var id = WorkspaceId.Create();
            const string sourceId = "aa4a06bb26864a6baea663a08053b385";
            var sourceRoot = Path.Combine(root, "synthetic-source");
            var session = await WorkspaceStore.OpenAsync(root, id, cancellationToken: TestContext.Current.CancellationToken);
            await session.GrantSourceAsync(sourceId, sourceRoot, cancellationToken: TestContext.Current.CancellationToken);
            await session.DisableSourceAsync(sourceId, cancellationToken: TestContext.Current.CancellationToken);

            var databases = WorkspaceDatabaseFiles.OpenAndInitialize(root, id, CancellationToken.None);
            using var cancellation = new CancellationTokenSource();
            var opener = new CancellationDuringOpenWorkspaceDatabaseOpener(databases.Workspace, cancellation);
            var values = new WorkspaceValuesStore(opener);

            Assert.Throws<OperationCanceledException>(() => values.EnableGrant(sourceId, sourceRoot, cancellation.Token));

            var observer = new WorkspaceValuesStore(databases.Workspace);
            Assert.False(observer.IsGrantEnabled(sourceId));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class CancellationDuringOpenWorkspaceDatabaseOpener(
        IWorkspaceDatabaseOpener inner,
        CancellationTokenSource cancellation) : IWorkspaceDatabaseOpener
    {
        public SqliteConnection Open()
        {
            var connection = inner.Open();
            cancellation.Cancel();
            return connection;
        }
    }
}
