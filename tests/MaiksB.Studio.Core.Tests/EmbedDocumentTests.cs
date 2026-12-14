using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class EmbedDocumentTests
{
    private static readonly WorkspaceId Workspace = WorkspaceId.Parse("0123456789abcdef0123456789abcdef");
    private const string SourceId = "abcdef0123456789abcdef0123456789";

    [Fact]
    public async Task ExecuteSegmentsAndCallsProviderWithExplicitProvenance()
    {
        var content = new string('a', EmbedDocument.MaximumScalarsPerSegment) +
                      new string('b', EmbedDocument.MaximumScalarsPerSegment + 7);
        var provider = new FakeEmbeddingProvider();

        var result = await new EmbedDocument(provider).ExecuteAsync(Workspace, SourceId, content,
            "synthetic-embedder", "fixture-revision-7");

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(new[] { "synthetic-embedder", "fixture-revision-7" },
            new[] { result.ModelId, result.ModelRevision });
        Assert.Equal(Workspace, result.WorkspaceId);
        Assert.Equal(SourceId, result.SourceId);
        Assert.Equal(DocumentRevision.Compute(content), result.DocumentRevision);
        Assert.Equal(3, result.Dimensions);
        Assert.Equal(3, result.Segments.Count);
        Assert.Equal((0, EmbedDocument.MaximumScalarsPerSegment),
            (result.Segments[0].StartUtf16, result.Segments[0].EndUtf16));
        Assert.Equal((EmbedDocument.MaximumScalarsPerSegment, EmbedDocument.MaximumScalarsPerSegment * 2),
            (result.Segments[1].StartUtf16, result.Segments[1].EndUtf16));
        Assert.Equal((EmbedDocument.MaximumScalarsPerSegment * 2, content.Length),
            (result.Segments[2].StartUtf16, result.Segments[2].EndUtf16));
        Assert.Equal(content, string.Concat(result.Segments.Select(segment => segment.Text)));
        Assert.Equal(new[] { 0f, 1f, 2f }, result.Segments[0].Vector);
        Assert.Equal(provider.LastInputs, result.Segments.Select(segment => segment.Text));
    }

    [Fact]
    public async Task SegmentationIsReproducibleAndUnicodeScalarIsNeverSplit()
    {
        var content = new string('x', EmbedDocument.MaximumScalarsPerSegment - 1) + "😀" + "tail";
        var first = await new EmbedDocument(new FakeEmbeddingProvider()).ExecuteAsync(Workspace, SourceId, content,
            "synthetic-embedder", "fixture-v1");
        var second = await new EmbedDocument(new FakeEmbeddingProvider()).ExecuteAsync(Workspace, SourceId, content,
            "synthetic-embedder", "fixture-v1");

        Assert.Equal(first.Segments.Select(segment => (segment.StartUtf16, segment.EndUtf16, segment.Text)),
            second.Segments.Select(segment => (segment.StartUtf16, segment.EndUtf16, segment.Text)));
        Assert.Equal(EmbedDocument.MaximumScalarsPerSegment + 1, first.Segments[0].EndUtf16);
        Assert.Equal("😀", first.Segments[0].Text[^2..]);
        Assert.Equal(EmbedDocument.MaximumScalarsPerSegment + 1, first.Segments[1].StartUtf16);
        Assert.Equal(content, string.Concat(first.Segments.Select(segment => segment.Text)));
    }

    [Fact]
    public async Task EmptyDocumentReturnsRevisionWithoutCallingProvider()
    {
        var provider = new FakeEmbeddingProvider();

        var result = await new EmbedDocument(provider).ExecuteAsync(Workspace, SourceId, string.Empty,
            "synthetic-embedder", "fixture-v1");

        Assert.Equal(0, provider.CallCount);
        Assert.Empty(result.Segments);
        Assert.Equal(0, result.Dimensions);
        Assert.Equal(DocumentRevision.Compute(string.Empty), result.DocumentRevision);
    }

    [Fact]
    public async Task WhitespaceOnlySegmentIsPreservedWithoutEmbeddingWhileFollowingTextIsEmbedded()
    {
        var content = new string(' ', EmbedDocument.MaximumScalarsPerSegment) + "x";
        var provider = new FakeEmbeddingProvider();

        var result = await new EmbedDocument(provider).ExecuteAsync(Workspace, SourceId, content,
            "synthetic-embedder", "fixture-v1");

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(new[] { "x" }, provider.LastInputs);
        Assert.Equal(2, result.Segments.Count);
        Assert.Equal(new string(' ', EmbedDocument.MaximumScalarsPerSegment), result.Segments[0].Text);
        Assert.Empty(result.Segments[0].Vector);
        Assert.Equal(0, result.Segments[0].StartUtf16);
        Assert.Equal(EmbedDocument.MaximumScalarsPerSegment, result.Segments[0].EndUtf16);
        Assert.Equal("x", result.Segments[1].Text);
        Assert.Equal(EmbedDocument.MaximumScalarsPerSegment, result.Segments[1].StartUtf16);
        Assert.Equal(content.Length, result.Segments[1].EndUtf16);
        Assert.Equal(new[] { 0f, 1f, 2f }, result.Segments[1].Vector);
        Assert.Equal(3, result.Dimensions);
        Assert.Equal(content, string.Concat(result.Segments.Select(segment => segment.Text)));
        Assert.Equal(DocumentRevision.Compute(content), result.DocumentRevision);
    }

    [Fact]
    public async Task WhitespaceOnlyDocumentKeepsSegmentsWithoutProviderVectors()
    {
        var content = new string(' ', EmbedDocument.MaximumScalarsPerSegment + 1);
        var provider = new FakeEmbeddingProvider();

        var result = await new EmbedDocument(provider).ExecuteAsync(Workspace, SourceId, content,
            "synthetic-embedder", "fixture-v1");

        Assert.Equal(0, provider.CallCount);
        Assert.Equal(2, result.Segments.Count);
        Assert.All(result.Segments, segment => Assert.Empty(segment.Vector));
        Assert.Equal(0, result.Dimensions);
        Assert.Equal(content, string.Concat(result.Segments.Select(segment => segment.Text)));
        Assert.Equal(DocumentRevision.Compute(content), result.DocumentRevision);
    }

    [Fact]
    public async Task WhitespaceOnlyMiddleSegmentDoesNotShiftFollowingVectorAlignment()
    {
        var first = "a" + new string(' ', EmbedDocument.MaximumScalarsPerSegment - 1);
        var content = first + new string(' ', EmbedDocument.MaximumScalarsPerSegment) + "z";
        var provider = new FakeEmbeddingProvider();

        var result = await new EmbedDocument(provider).ExecuteAsync(Workspace, SourceId, content,
            "synthetic-embedder", "fixture-v1");

        Assert.Equal(new[] { first, "z" }, provider.LastInputs);
        Assert.Equal(3, result.Segments.Count);
        Assert.Equal(new[] { 0f, 1f, 2f }, result.Segments[0].Vector);
        Assert.Empty(result.Segments[1].Vector);
        Assert.Equal(new[] { 1f, 2f, 3f }, result.Segments[2].Vector);
        Assert.Equal(content, string.Concat(result.Segments.Select(segment => segment.Text)));
    }

    [Fact]
    public async Task OverlongDocumentIsRejectedBeforeProviderCall()
    {
        var provider = new FakeEmbeddingProvider();
        var content = new string('x', EmbedDocument.MaximumScalarsPerSegment * EmbedDocument.MaximumSegments + 1);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new EmbedDocument(provider).ExecuteAsync(
            Workspace, SourceId, content, "synthetic-embedder", "fixture-v1"));

        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task CancellationBeforeProviderAwaitStopsWithoutCallingProvider()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var provider = new FakeEmbeddingProvider();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EmbedDocument(provider).ExecuteAsync(
            Workspace, SourceId, "synthetic", "synthetic-embedder", "fixture-v1", cancellation.Token));

        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task CancellationAfterProviderAwaitRejectsLateResult()
    {
        using var cancellation = new CancellationTokenSource();
        var provider = new FakeEmbeddingProvider(() => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EmbedDocument(provider).ExecuteAsync(
            Workspace, SourceId, "synthetic", "synthetic-embedder", "fixture-v1", cancellation.Token));

        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task InvalidSourceIdentityIsRejectedBeforeProviderCall()
    {
        var provider = new FakeEmbeddingProvider();

        var error = await Assert.ThrowsAsync<ArgumentException>(() => new EmbedDocument(provider).ExecuteAsync(Workspace,
            "source-id", "synthetic", "model", "revision"));

        Assert.Equal(0, provider.CallCount);
        Assert.Equal("sourceId", error.ParamName);
    }

    [Fact]
    public async Task UnpairedSurrogateIsRejectedBeforeProviderCall()
    {
        var provider = new FakeEmbeddingProvider();
        var invalidUtf16 = new string('\ud800', 1);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => new EmbedDocument(provider).ExecuteAsync(Workspace,
            SourceId, invalidUtf16, "model", "revision"));

        Assert.Equal(0, provider.CallCount);
        Assert.Equal("content", error.ParamName);
    }

    private sealed class FakeEmbeddingProvider(Action? afterAwait = null) : ILocalEmbeddingProvider
    {
        public int CallCount { get; private set; }
        public IReadOnlyList<string> LastInputs { get; private set; } = Array.Empty<string>();

        public Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastInputs = request.Inputs.ToArray();
            afterAwait?.Invoke();
            IReadOnlyList<IReadOnlyList<float>> vectors = request.Inputs
                .Select((_, index) => (IReadOnlyList<float>)new[] { (float)index, index + 1f, index + 2f }).ToArray();
            return Task.FromResult(new EmbeddingModelResponse(request.ModelId, vectors));
        }
    }
}
