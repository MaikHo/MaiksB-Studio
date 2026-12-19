using MaiksB.Studio.Core.LearningPaths;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class LearningPathOperationsTests
{
    [Fact]
    public async Task RenameRejectsWrongWorkspaceMissingPathInvalidNameAndCancellationWithoutWrites()
    {
        var selected = WorkspaceId.Create();
        var other = WorkspaceId.Create();
        var store = new MemoryStore(selected.Value);
        var path = WorkspaceLearningPath.Create("Original");
        store.Paths.Add(path);
        var operations = new LearningPathOperations();

        Assert.Equal(LearningPathOperationStatus.WorkspaceMismatch,
            (await operations.RenameAsync(other, store, path.Id, "Wrong workspace")).Status);
        Assert.Equal(LearningPathOperationStatus.NotFound,
            (await operations.RenameAsync(selected, store, Guid.NewGuid().ToString("N"), "Missing")).Status);
        Assert.Equal(LearningPathOperationStatus.InvalidName,
            (await operations.RenameAsync(selected, store, path.Id, " \t ")).Status);
        Assert.Equal(LearningPathOperationStatus.InvalidName,
            (await operations.RenameAsync(selected, store, path.Id,
                new string('x', WorkspaceLearningPath.MaximumNameLength + 1))).Status);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operations.RenameAsync(selected, store, path.Id, "Cancelled", cancellation.Token));

        Assert.Equal(path, Assert.Single(store.Paths));
        Assert.Equal(0, store.UpdateCount);
    }

    private sealed class MemoryStore(string workspaceId) : IWorkspaceLearningPathStore
    {
        public string WorkspaceId { get; } = workspaceId;
        public List<WorkspaceLearningPath> Paths { get; } = [];
        public int UpdateCount { get; private set; }
        public Task CreateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<WorkspaceLearningPath?> GetLearningPathAsync(string pathId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Paths.SingleOrDefault(path => path.Id == pathId));
        public Task<IReadOnlyList<WorkspaceLearningPath>> ListLearningPathsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WorkspaceLearningPath>>(Paths);
        public Task<bool> UpdateLearningPathAsync(WorkspaceLearningPath path, CancellationToken cancellationToken = default)
        {
            UpdateCount++;
            var index = Paths.FindIndex(existing => existing.Id == path.Id);
            if (index < 0) return Task.FromResult(false);
            Paths[index] = path;
            return Task.FromResult(true);
        }
    }
}
