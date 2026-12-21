using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class EmbedSelectedSearchHitIntegrationTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RealSyntheticWorkspaceSessionResolvesSelectedFileAndReturnsTransientProvenance()
    {
        using var testRoot = new TemporaryDirectory();
        var dataRoot = Path.Combine(testRoot.Path, "embedding-workspace-" + Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(dataRoot, "synthetic-source");
        Directory.CreateDirectory(sourceRoot);
        const string relativePath = "selected.md";
        const string content = "synthetic workspace document selected for embedding";
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, relativePath), content);
        var workspaceId = WorkspaceId.Create();
        var sourceId = Guid.NewGuid().ToString("N");
        IWorkspaceSession? session = null;
        IWorkspaceResources? owner = null;
        try
        {
            session = await new WorkspaceStoreFactory().OpenAsync(dataRoot, workspaceId, CancellationToken.None);
            await session.GrantSourceAsync(workspaceId.Value, sourceId, sourceRoot, CancellationToken.None);
            var grants = await session.ReadSourceGrantsAsync(workspaceId.Value, CancellationToken.None);
            var grant = Assert.Single(grants);
            var scanner = new MarkdownSourceScanner();
            owner = new WorkspaceResourcesFactory(scanner).Create(session, grants, CancellationToken.None);
            var provider = new SyntheticEmbeddingProvider();
            var hit = new SearchHit(workspaceId.Value, sourceId, relativePath, DocumentRevision.Compute(content),
                "synthetic search excerpt");

            var result = await new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider).ExecuteAsync(
                session, owner, workspaceId.Value, hit, grants, "synthetic-embedder", "fixture-revision-7");

            Assert.Equal(EmbedSelectedSearchHitDisposition.Embedded, result.Disposition);
            Assert.Equal((workspaceId.Value, sourceId, relativePath, DocumentRevision.Compute(content)),
                (result.Identity?.WorkspaceId, result.Identity?.SourceId, result.Identity?.RelativePath, result.Identity?.Revision));
            Assert.Equal("synthetic-embedder", result.ModelId);
            Assert.Equal("fixture-revision-7", result.ModelRevision);
            Assert.Equal(3, result.Dimensions);
            Assert.Equal(new[] { 0f, 1f, 2f }, Assert.Single(result.Segments).Vector);
            Assert.Equal(1, provider.CallCount);
            Assert.DoesNotContain(content, System.Text.Json.JsonSerializer.Serialize(result), StringComparison.Ordinal);
            owner.Retire();
            Assert.True(owner is IWorkspaceRetirementState { IsRetired: true });
        }
        finally
        {
            if (owner is not null) await owner.DisposeAsync();
            if (session is IAsyncDisposable asyncSession) await asyncSession.DisposeAsync();
            else (session as IDisposable)?.Dispose();
            if (Directory.Exists(dataRoot)) Directory.Delete(dataRoot, recursive: true);
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task RealWorkspaceOwnerRetirementWhileProviderIsPendingDiscardsLateVectors()
    {
        using var testRoot = new TemporaryDirectory();
        var dataRoot = Path.Combine(testRoot.Path, "embedding-retirement-workspace-" + Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(dataRoot, "synthetic-source");
        Directory.CreateDirectory(sourceRoot);
        const string relativePath = "selected.md";
        const string content = "synthetic workspace document selected for retirement";
        await File.WriteAllTextAsync(Path.Combine(sourceRoot, relativePath), content);
        var workspaceId = WorkspaceId.Create();
        var sourceId = Guid.NewGuid().ToString("N");
        IWorkspaceSession? session = null;
        IWorkspaceResources? owner = null;
        try
        {
            session = await new WorkspaceStoreFactory().OpenAsync(dataRoot, workspaceId, CancellationToken.None);
            await session.GrantSourceAsync(workspaceId.Value, sourceId, sourceRoot, CancellationToken.None);
            var grants = await session.ReadSourceGrantsAsync(workspaceId.Value, CancellationToken.None);
            var scanner = new MarkdownSourceScanner();
            owner = new WorkspaceResourcesFactory(scanner).Create(session, grants, CancellationToken.None);
            var provider = new BlockingSyntheticEmbeddingProvider();
            var hit = new SearchHit(workspaceId.Value, sourceId, relativePath, DocumentRevision.Compute(content),
                "synthetic search excerpt");
            var operation = new EmbedSelectedSearchHit(new OpenSearchHit(scanner), provider).ExecuteAsync(
                session, owner, workspaceId.Value, hit, grants, "synthetic-embedder", "fixture-revision-7");

            await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            owner.Retire();
            Assert.True(owner is IWorkspaceRetirementState { IsRetired: true });
            Assert.False(owner.IsDisposed);
            provider.Release.TrySetResult();

            var result = await operation.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(EmbedSelectedSearchHitDisposition.OwnerRetired, result.Disposition);
            Assert.Empty(result.Segments);
            Assert.Null(result.Identity);
            Assert.Equal(1, provider.CallCount);
        }
        finally
        {
            if (owner is not null) await owner.DisposeAsync();
            if (session is IAsyncDisposable asyncSession) await asyncSession.DisposeAsync();
            else (session as IDisposable)?.Dispose();
            if (Directory.Exists(dataRoot)) Directory.Delete(dataRoot, recursive: true);
        }
    }

    private sealed class SyntheticEmbeddingProvider : ILocalEmbeddingProvider
    {
        public int CallCount { get; private set; }
        public Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            CallCount++;
            IReadOnlyList<IReadOnlyList<float>> vectors = request.Inputs
                .Select(_ => (IReadOnlyList<float>)new[] { 0f, 1f, 2f }).ToArray();
            return Task.FromResult(new EmbeddingModelResponse(request.ModelId, vectors));
        }
    }

    private sealed class BlockingSyntheticEmbeddingProvider : ILocalEmbeddingProvider
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount { get; private set; }
        public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            CallCount++;
            Started.TrySetResult();
            await Release.Task.ConfigureAwait(false); // Deliberately ignores cancellation.
            IReadOnlyList<IReadOnlyList<float>> vectors = request.Inputs
                .Select(_ => (IReadOnlyList<float>)new[] { 0f, 1f, 2f }).ToArray();
            return new EmbeddingModelResponse(request.ModelId, vectors);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; }

        public TemporaryDirectory()
        {
            var raw = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(raw);
            Path = ResolveAliases(raw);
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);

        private static string ResolveAliases(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var current = System.IO.Path.GetPathRoot(full)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, full)
                         .Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    current = target.FullName;
            }
            return current;
        }
    }
}
