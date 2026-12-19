using System.Text;

namespace MaiksB.Studio.Core.Models;

/// <summary>One explicitly selected, bounded request to a local embedding model.</summary>
public sealed class EmbeddingProbeRequest
{
    /// <summary>Maximum number of input strings in one probe batch.</summary>
    public const int MaximumInputCount = 8;

    /// <summary>Maximum UTF-8 bytes for one input string.</summary>
    public const int MaximumInputBytes = 64 * 1024;

    /// <summary>Maximum UTF-8 bytes across the complete probe batch.</summary>
    public const int MaximumTotalInputBytes = 256 * 1024;

    /// <summary>Maximum requested or returned vector dimensions.</summary>
    public const int MaximumDimensions = 4096;

    private EmbeddingProbeRequest(string modelId, IReadOnlyList<string> inputs, int? dimensions)
    {
        ModelId = modelId;
        Inputs = inputs;
        Dimensions = dimensions;
    }

    /// <summary>Gets the exact model identifier selected by the caller.</summary>
    public string ModelId { get; }

    /// <summary>Gets the bounded, immutable input batch.</summary>
    public IReadOnlyList<string> Inputs { get; }

    /// <summary>Gets the optional exact dimension count requested from the provider.</summary>
    public int? Dimensions { get; }

    /// <summary>Creates a validated request and takes a defensive copy of its input strings.</summary>
    public static EmbeddingProbeRequest Create(string modelId, IReadOnlyList<string> inputs, int? dimensions = null)
    {
        ArgumentNullException.ThrowIfNull(modelId);
        ArgumentNullException.ThrowIfNull(inputs);
        if (string.IsNullOrWhiteSpace(modelId) || Encoding.UTF8.GetByteCount(modelId) > 512)
            throw new ArgumentException("A bounded explicit model identifier is required.", nameof(modelId));
        if (inputs.Count is < 1 or > MaximumInputCount)
            throw new ArgumentOutOfRangeException(nameof(inputs), "The embedding batch must contain between one and eight inputs.");
        if (dimensions is <= 0 or > MaximumDimensions)
            throw new ArgumentOutOfRangeException(nameof(dimensions), "Requested dimensions must be between one and 4096.");

        var copy = new string[inputs.Count];
        var totalBytes = 0;
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            if (string.IsNullOrWhiteSpace(input))
                throw new ArgumentException("Embedding inputs must be non-empty.", nameof(inputs));
            var byteCount = Encoding.UTF8.GetByteCount(input);
            if (byteCount > MaximumInputBytes)
                throw new ArgumentOutOfRangeException(nameof(inputs), "An embedding input exceeded its byte limit.");
            totalBytes = checked(totalBytes + byteCount);
            if (totalBytes > MaximumTotalInputBytes)
                throw new ArgumentOutOfRangeException(nameof(inputs), "The embedding batch exceeded its total byte limit.");
            copy[index] = input;
        }

        return new EmbeddingProbeRequest(modelId, Array.AsReadOnly(copy), dimensions);
    }
}

/// <summary>Provider response before application-level validation.</summary>
/// <param name="ModelId">Model identifier returned by the provider.</param>
/// <param name="Vectors">One vector per submitted input.</param>
public sealed record EmbeddingModelResponse(string ModelId, IReadOnlyList<IReadOnlyList<float>> Vectors);

/// <summary>Stable, safe categories for expected failures from a local embedding provider.</summary>
public enum EmbeddingProviderErrorKind
{
    /// <summary>The explicitly configured loopback provider could not be reached.</summary>
    ConnectionFailed,
    /// <summary>The provider operation exceeded its configured timeout.</summary>
    TimedOut,
    /// <summary>The provider rejected the request or did not approve the selected model.</summary>
    RequestRejected,
    /// <summary>The selected model is unavailable.</summary>
    ModelUnavailable,
    /// <summary>The selected model was not classified as local or did not support embeddings.</summary>
    ModelNotLocal,
    /// <summary>The provider response did not satisfy the embedding protocol.</summary>
    InvalidResponse,
    /// <summary>The provider response exceeded its configured byte limit.</summary>
    ResponseLimitExceeded
}

/// <summary>An expected embedding-provider failure without endpoint, input, or raw server details.</summary>
public sealed class EmbeddingProviderException : Exception
{
    /// <summary>Creates a provider failure with only its safe category.</summary>
    public EmbeddingProviderException(EmbeddingProviderErrorKind kind)
        : base(kind switch
        {
            EmbeddingProviderErrorKind.ConnectionFailed => "The local embedding provider could not be reached.",
            EmbeddingProviderErrorKind.TimedOut => "The local embedding provider timed out.",
            EmbeddingProviderErrorKind.RequestRejected => "The local embedding provider rejected the request.",
            EmbeddingProviderErrorKind.ModelUnavailable => "The selected embedding model is unavailable.",
            EmbeddingProviderErrorKind.ModelNotLocal => "The selected model is not approved for local embeddings.",
            EmbeddingProviderErrorKind.InvalidResponse => "The local embedding provider returned an invalid response.",
            EmbeddingProviderErrorKind.ResponseLimitExceeded => "The local embedding response exceeded its limit.",
            _ => "The local embedding provider failed."
        })
    {
        Kind = kind;
    }

    /// <summary>Gets the safe failure category.</summary>
    public EmbeddingProviderErrorKind Kind { get; }
}

/// <summary>Provider-neutral operation used by the explicit embedding protocol probe.</summary>
public interface ILocalEmbeddingProvider
{
    /// <summary>Generates one vector per bounded input for the explicitly selected model.</summary>
    Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request, CancellationToken cancellationToken);
}

/// <summary>Validated, transient embedding results returned by the probe; no persistence is implied.</summary>
public sealed class EmbeddingProbeResult
{
    internal EmbeddingProbeResult(string modelId, IReadOnlyList<IReadOnlyList<float>> vectors, int dimensions)
    {
        ModelId = modelId;
        Vectors = vectors;
        Dimensions = dimensions;
    }

    /// <summary>Gets the exact validated model identifier.</summary>
    public string ModelId { get; }

    /// <summary>Gets the transient vectors, in the same order as the request inputs.</summary>
    public IReadOnlyList<IReadOnlyList<float>> Vectors { get; }

    /// <summary>Gets the common dimension count for every vector.</summary>
    public int Dimensions { get; }
}

/// <summary>Runs a bounded embedding request through an explicitly supplied local provider.</summary>
public sealed class LocalEmbeddingProbe(ILocalEmbeddingProvider provider)
{
    /// <summary>Generates and validates a transient vector batch; this operation has no persistence side effect.</summary>
    public async Task<EmbeddingProbeResult> ExecuteAsync(string modelId, IReadOnlyList<string> inputs,
        int? dimensions = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var request = EmbeddingProbeRequest.Create(modelId, inputs, dimensions);
        cancellationToken.ThrowIfCancellationRequested();
        var response = await provider.GenerateAsync(request, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return ValidateResponse(request, response);
    }

    private static EmbeddingProbeResult ValidateResponse(EmbeddingProbeRequest request, EmbeddingModelResponse response)
    {
        if (response is null || !string.Equals(response.ModelId, request.ModelId, StringComparison.Ordinal) ||
            response.Vectors is null || response.Vectors.Count != request.Inputs.Count || response.Vectors.Count == 0)
            throw InvalidResponse();

        var dimensions = response.Vectors[0]?.Count ?? 0;
        if (dimensions is < 1 or > EmbeddingProbeRequest.MaximumDimensions ||
            (request.Dimensions is int expectedDimensions && dimensions != expectedDimensions))
            throw InvalidResponse();

        foreach (var vector in response.Vectors)
        {
            if (vector is null || vector.Count != dimensions || vector.Any(value => !float.IsFinite(value)))
                throw InvalidResponse();
        }

        var vectors = response.Vectors
            .Select(vector => (IReadOnlyList<float>)Array.AsReadOnly(vector.ToArray()))
            .ToArray();
        return new EmbeddingProbeResult(response.ModelId, Array.AsReadOnly(vectors), dimensions);
    }

    private static EmbeddingProviderException InvalidResponse() => new(EmbeddingProviderErrorKind.InvalidResponse);
}
