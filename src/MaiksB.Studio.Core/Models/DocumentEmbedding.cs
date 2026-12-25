using System.Buffers;
using System.Text;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Models;

/// <summary>One deterministic, bounded text segment with its exact UTF-16 source positions and optional vector.</summary>
/// <remarks><see cref="Vector"/> is empty when this segment contains only whitespace and was not sent to the provider.</remarks>
public sealed record DocumentEmbeddingSegment(int StartUtf16, int EndUtf16, string Text,
    IReadOnlyList<float> Vector);

/// <summary>Transient document embeddings bound to one explicit workspace, source, and content revision.</summary>
/// <remarks>This result is not authorization, persisted state, or evidence of current grant status.</remarks>
public sealed class DocumentEmbeddingResult
{
    internal DocumentEmbeddingResult(WorkspaceId workspaceId, string sourceId, string documentRevision,
        string modelId, string modelRevision, int dimensions, IReadOnlyList<DocumentEmbeddingSegment> segments)
    {
        WorkspaceId = workspaceId;
        SourceId = sourceId;
        DocumentRevision = documentRevision;
        ModelId = modelId;
        ModelRevision = modelRevision;
        Dimensions = dimensions;
        Segments = segments;
    }

    /// <summary>The caller-supplied opaque workspace identity; it does not prove that a grant was checked.</summary>
    public WorkspaceId WorkspaceId { get; }
    /// <summary>The caller-supplied source identity; it does not prove that the source is currently enabled.</summary>
    public string SourceId { get; }
    /// <summary>Lowercase SHA-256 revision computed from the exact UTF-8 document content.</summary>
    public string DocumentRevision { get; }
    /// <summary>The exact explicitly selected provider model identifier.</summary>
    public string ModelId { get; }
    /// <summary>The explicit caller-supplied model revision label; it is provenance, not provider attestation.</summary>
    public string ModelRevision { get; }
    /// <summary>Verified common vector dimension, or zero when the empty document produced no vectors.</summary>
    public int Dimensions { get; }
    /// <summary>Ordered segments and validated vectors; empty when the document contains no text.</summary>
    public IReadOnlyList<DocumentEmbeddingSegment> Segments { get; }
}

/// <summary>Segments explicit document text by Unicode scalar count and obtains validated vectors from a provider.</summary>
/// <remarks>
/// This small use case accepts caller-provided identity labels and text. It does not load documents, consult a
/// workspace session, or validate grants. Positions are UTF-16 string offsets; the boundary is 2048 Unicode
/// scalar values per segment, not a tokenizer or model token limit.
/// </remarks>
public sealed class EmbedDocument(ILocalEmbeddingProvider provider)
{
    /// <summary>Maximum Unicode scalar values in one output segment.</summary>
    public const int MaximumScalarsPerSegment = 2048;
    /// <summary>Maximum number of segments sent in one bounded provider request.</summary>
    public const int MaximumSegments = 8;

    /// <summary>Embeds only the supplied text and returns verified vectors with source offsets and provenance.</summary>
    public async Task<DocumentEmbeddingResult> ExecuteAsync(WorkspaceId workspaceId, string sourceId,
        string documentContent, string modelId, string modelRevision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(sourceId);
        ArgumentNullException.ThrowIfNull(documentContent);
        ArgumentNullException.ThrowIfNull(modelId);
        ArgumentNullException.ThrowIfNull(modelRevision);

        if (!WorkspaceId.TryParse(workspaceId.Value, out var validWorkspaceId))
            throw new ArgumentException("A canonical workspace identity is required.", nameof(workspaceId));
        if (!Guid.TryParseExact(sourceId, "N", out var parsedSourceId) ||
            !string.Equals(parsedSourceId.ToString("N"), sourceId, StringComparison.Ordinal))
            throw new ArgumentException("A canonical source identity is required.", nameof(sourceId));
        ValidateLabel(modelId, nameof(modelId));
        ValidateLabel(modelRevision, nameof(modelRevision));
        cancellationToken.ThrowIfCancellationRequested();

        var segments = Segment(documentContent);
        var revision = DocumentRevision.Compute(documentContent);
        cancellationToken.ThrowIfCancellationRequested();
        if (segments.Count == 0)
            return new DocumentEmbeddingResult(validWorkspaceId, sourceId, revision, modelId, modelRevision, 0,
                Array.Empty<DocumentEmbeddingSegment>());

        var providerSegments = segments.Where(segment => !string.IsNullOrWhiteSpace(segment.Text)).ToArray();
        if (providerSegments.Length == 0)
        {
            var whitespaceOnlySegments = segments.Select(segment => new DocumentEmbeddingSegment(segment.StartUtf16,
                segment.EndUtf16, segment.Text, Array.Empty<float>())).ToArray();
            return new DocumentEmbeddingResult(validWorkspaceId, sourceId, revision, modelId, modelRevision, 0,
                Array.AsReadOnly(whitespaceOnlySegments));
        }

        var probe = await new LocalEmbeddingProbe(provider).ExecuteAsync(modelId,
            providerSegments.Select(segment => segment.Text).ToArray(), cancellationToken: cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var vectorIndex = 0;
        var resultSegments = segments.Select(segment => new DocumentEmbeddingSegment(segment.StartUtf16,
            segment.EndUtf16, segment.Text,
            string.IsNullOrWhiteSpace(segment.Text)
                ? Array.Empty<float>()
                : Array.AsReadOnly(probe.Vectors[vectorIndex++].ToArray()))).ToArray();
        return new DocumentEmbeddingResult(validWorkspaceId, sourceId, revision, probe.ModelId, modelRevision,
            probe.Dimensions, Array.AsReadOnly(resultSegments));
    }

    private static void ValidateLabel(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || Encoding.UTF8.GetByteCount(value) > 512)
            throw new ArgumentException("An explicit bounded model identifier and revision are required.", parameterName);
    }

    internal static List<SegmentSlice> Segment(string content)
    {
        var segments = new List<SegmentSlice>();
        if (content.Length == 0) return segments;

        var segmentStart = 0;
        var scalarCount = 0;
        for (var index = 0; index < content.Length;)
        {
            var status = Rune.DecodeFromUtf16(content.AsSpan(index), out _, out var consumed);
            if (status != OperationStatus.Done)
                throw new ArgumentException("Document text must contain valid UTF-16.", nameof(content));
            index += consumed;
            scalarCount++;
            if (scalarCount != MaximumScalarsPerSegment) continue;

            segments.Add(new SegmentSlice(segmentStart, index, content.Substring(segmentStart, index - segmentStart)));
            if (segments.Count == MaximumSegments)
            {
                if (index != content.Length)
                    throw new ArgumentOutOfRangeException(nameof(content), "The document exceeded the segment limit.");
                return segments;
            }
            segmentStart = index;
            scalarCount = 0;
        }

        if (segmentStart < content.Length)
            segments.Add(new SegmentSlice(segmentStart, content.Length, content[segmentStart..]));
        if (segments.Count > MaximumSegments)
            throw new ArgumentOutOfRangeException(nameof(content), "The document exceeded the segment limit.");
        return segments;
    }

    internal sealed record SegmentSlice(int StartUtf16, int EndUtf16, string Text);
}
