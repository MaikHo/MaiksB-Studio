using System.Text.Json;
using MaiksB.Studio.Core.Models;

namespace MaiksB.Studio.Infrastructure.Models;

/// <summary>Separate, bounded Ollama embedding adapter using the native /api/embed JSON endpoint.</summary>
public sealed class OllamaEmbeddingAdapter : ILocalEmbeddingProvider, IDisposable
{
    private const int MaximumModels = 64;
    private readonly LocalModelProviderHttpTransport _transport;

    /// <summary>Creates an adapter for an explicitly supplied numeric-loopback Ollama profile.</summary>
    public OllamaEmbeddingAdapter(LocalModelProviderProfile profile) => _transport = new LocalModelProviderHttpTransport(profile);

    internal OllamaEmbeddingAdapter(LocalModelProviderProfile profile, HttpMessageHandler handler) =>
        _transport = new LocalModelProviderHttpTransport(profile, handler);

    /// <inheritdoc />
    public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            using var operation = _transport.BeginOperation(cancellationToken);
            await EnsureLocalEmbeddingModelAsync(request.ModelId, operation).ConfigureAwait(false);
            operation.Token.ThrowIfCancellationRequested();

            object input = request.Inputs.Count == 1 ? request.Inputs[0] : request.Inputs.ToArray();
            object payload = request.Dimensions is int dimensions
                ? new { model = request.ModelId, input, truncate = false, dimensions }
                : new { model = request.ModelId, input, truncate = false };
            using var embedRequest = LocalModelProviderHttpTransport.CreateJsonPost("api/embed", payload);
            using var embedResponse = await _transport.SendAsync(embedRequest, operation).ConfigureAwait(false);
            LocalModelProviderHttpTransport.EnsureSuccess(embedResponse, modelRequest: true);
            var bytes = await _transport.ReadJsonBodyAsync(embedResponse.Content, operation).ConfigureAwait(false);
            return ParseEmbeddingResponse(bytes, request);
        }
        catch (TextModelProviderException error)
        {
            throw new EmbeddingProviderException(MapError(error.Kind));
        }
    }

    /// <summary>Releases the owned HTTP client.</summary>
    public void Dispose() => _transport.Dispose();

    private async Task EnsureLocalEmbeddingModelAsync(string modelId,
        LocalModelProviderHttpTransport.Operation operation)
    {
        using var tagsRequest = LocalModelProviderHttpTransport.CreateGet("api/tags");
        using var tagsResponse = await _transport.SendAsync(tagsRequest, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(tagsResponse);
        var tagsBytes = await _transport.ReadJsonBodyAsync(tagsResponse.Content, operation).ConfigureAwait(false);
        using var tagsJson = ParseJson(tagsBytes);
        if (tagsJson.RootElement.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnownProperties(tagsJson.RootElement, "models") ||
            !tagsJson.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array ||
            models.GetArrayLength() > MaximumModels)
            throw InvalidResponse();

        var found = false;
        foreach (var model in models.EnumerateArray())
        {
            if (model.ValueKind != JsonValueKind.Object ||
                HasDuplicateKnownProperties(model, "model", "name", "remote_model", "remote_host") ||
                !TryGetBoundedString(model, "model", 512, out var id) ||
                !TryGetBoundedString(model, "name", 512, out _))
                throw InvalidResponse();
            if (!string.Equals(id, modelId, StringComparison.Ordinal)) continue;
            if (HasRemoteMetadata(model)) throw new EmbeddingProviderException(EmbeddingProviderErrorKind.ModelNotLocal);
            if (found) throw InvalidResponse();
            found = true;
        }

        if (!found) throw new EmbeddingProviderException(EmbeddingProviderErrorKind.ModelUnavailable);
        operation.Token.ThrowIfCancellationRequested();

        using var showRequest = LocalModelProviderHttpTransport.CreateJsonPost("api/show", new { model = modelId });
        using var showResponse = await _transport.SendAsync(showRequest, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(showResponse, modelRequest: true);
        var showBytes = await _transport.ReadJsonBodyAsync(showResponse.Content, operation).ConfigureAwait(false);
        using var showJson = ParseJson(showBytes);
        if (showJson.RootElement.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnownProperties(showJson.RootElement, "capabilities", "remote_model", "remote_host"))
            throw InvalidResponse();
        if (HasRemoteMetadata(showJson.RootElement))
            throw new EmbeddingProviderException(EmbeddingProviderErrorKind.ModelNotLocal);
        if (!showJson.RootElement.TryGetProperty("capabilities", out var capabilities) ||
            capabilities.ValueKind != JsonValueKind.Array)
            throw InvalidResponse();

        var supportsEmbeddings = false;
        foreach (var capability in capabilities.EnumerateArray())
        {
            if (capability.ValueKind != JsonValueKind.String) throw InvalidResponse();
            if (string.Equals(capability.GetString(), "embedding", StringComparison.Ordinal)) supportsEmbeddings = true;
        }
        if (!supportsEmbeddings)
            throw new EmbeddingProviderException(EmbeddingProviderErrorKind.ModelNotLocal);
    }

    private static EmbeddingModelResponse ParseEmbeddingResponse(byte[] bytes, EmbeddingProbeRequest request)
    {
        using var json = ParseJson(bytes);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            HasDuplicateKnownProperties(root, "model", "embeddings") ||
            !TryGetBoundedString(root, "model", 512, out var modelId) ||
            !string.Equals(modelId, request.ModelId, StringComparison.Ordinal) ||
            !root.TryGetProperty("embeddings", out var embeddings) || embeddings.ValueKind != JsonValueKind.Array ||
            embeddings.GetArrayLength() != request.Inputs.Count)
            throw InvalidResponse();

        var vectors = new List<IReadOnlyList<float>>(embeddings.GetArrayLength());
        var dimensions = request.Dimensions;
        foreach (var embedding in embeddings.EnumerateArray())
        {
            if (embedding.ValueKind != JsonValueKind.Array ||
                embedding.GetArrayLength() is < 1 or > EmbeddingProbeRequest.MaximumDimensions)
                throw InvalidResponse();
            var vectorDimensions = embedding.GetArrayLength();
            if (dimensions is int expected && vectorDimensions != expected)
                throw InvalidResponse();
            dimensions ??= vectorDimensions;

            var vector = new float[vectorDimensions];
            var index = 0;
            foreach (var item in embedding.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetSingle(out var value) || !float.IsFinite(value))
                    throw InvalidResponse();
                vector[index++] = value;
            }
            vectors.Add(Array.AsReadOnly(vector));
        }

        return new EmbeddingModelResponse(modelId, Array.AsReadOnly(vectors.ToArray()));
    }

    private static bool TryGetBoundedString(JsonElement element, string propertyName, int maximumLength,
        out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.String)
            return false;
        var candidate = property.GetString();
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > maximumLength) return false;
        value = candidate;
        return true;
    }

    private static bool HasDuplicateKnownProperties(JsonElement element, params string[] propertyNames)
    {
        var knownNames = new HashSet<string>(propertyNames, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            string propertyName;
            try
            {
                propertyName = property.Name;
            }
            catch (InvalidOperationException)
            {
                return true;
            }

            if (knownNames.Contains(propertyName) && !seen.Add(propertyName)) return true;
        }
        return false;
    }

    private static bool HasRemoteMetadata(JsonElement element) =>
        element.TryGetProperty("remote_model", out _) || element.TryGetProperty("remote_host", out _);

    private static JsonDocument ParseJson(ReadOnlyMemory<byte> bytes)
    {
        try { return JsonDocument.Parse(bytes); }
        catch (JsonException) { throw InvalidResponse(); }
    }

    private static EmbeddingProviderErrorKind MapError(TextModelProviderErrorKind kind) => kind switch
    {
        TextModelProviderErrorKind.ConnectionFailed => EmbeddingProviderErrorKind.ConnectionFailed,
        TextModelProviderErrorKind.TimedOut => EmbeddingProviderErrorKind.TimedOut,
        TextModelProviderErrorKind.RequestRejected => EmbeddingProviderErrorKind.RequestRejected,
        TextModelProviderErrorKind.ModelUnavailable => EmbeddingProviderErrorKind.ModelUnavailable,
        TextModelProviderErrorKind.ModelNotLocal => EmbeddingProviderErrorKind.ModelNotLocal,
        TextModelProviderErrorKind.InvalidResponse => EmbeddingProviderErrorKind.InvalidResponse,
        TextModelProviderErrorKind.ResponseLimitExceeded => EmbeddingProviderErrorKind.ResponseLimitExceeded,
        _ => EmbeddingProviderErrorKind.RequestRejected
    };

    private static EmbeddingProviderException InvalidResponse() =>
        new(EmbeddingProviderErrorKind.InvalidResponse);
}
