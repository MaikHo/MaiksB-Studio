using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Models;

namespace MaiksB.Studio.Infrastructure.Models;

/// <summary>Ollama adapter using its native model-list, show, and NDJSON chat endpoints.</summary>
public sealed class OllamaTextModelProvider : ITextModelProvider, IPrivateLanTextModelProviderFactory, IDisposable
{
    private const int MaximumModels = 64;
    private const int MaximumOutputCharacters = 2 * 1024 * 1024;
    private readonly LocalModelProviderHttpTransport _transport;
    private readonly TimeSpan _timeout;

    /// <summary>Creates an adapter for the explicitly supplied loopback endpoint.</summary>
    public OllamaTextModelProvider(LocalModelProviderProfile profile)
    {
        _timeout = profile?.Timeout ?? throw new ArgumentNullException(nameof(profile));
        _transport = new LocalModelProviderHttpTransport(profile);
    }

    internal OllamaTextModelProvider(LocalModelProviderProfile profile, HttpMessageHandler handler, TimeProvider? clock = null)
    {
        _timeout = profile?.Timeout ?? throw new ArgumentNullException(nameof(profile));
        _transport = new LocalModelProviderHttpTransport(profile, handler, clock);
    }

    /// <inheritdoc />
    public string ProviderId => "ollama";

    /// <inheritdoc />
    public ITextModelProvider CreatePrivateLanProvider(Uri baseAddress, bool acknowledgeUnencryptedHttp) =>
        new OllamaTextModelProvider(new LocalModelProviderProfile(baseAddress, _timeout,
            allowPrivateLan: true, allowUnencryptedLan: acknowledgeUnencryptedHttp));

    /// <inheritdoc />
    public async Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
    {
        using var operation = _transport.BeginOperation(cancellationToken);
        var models = await ReadTagsAsync(operation).ConfigureAwait(false);
        return new TextModelProviderStatus(IsAvailable: true, ModelCount: models.Count(model => !model.HasRemoteMetadata));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
    {
        using var operation = _transport.BeginOperation(cancellationToken);
        var taggedModels = await ReadTagsAsync(operation).ConfigureAwait(false);
        var models = new List<TextModel>();
        foreach (var taggedModel in taggedModels)
        {
            operation.Token.ThrowIfCancellationRequested();
            if (taggedModel.HasRemoteMetadata) continue;
            var show = await ReadModelInfoAsync(taggedModel.Id, operation).ConfigureAwait(false);
            if (show.HasRemoteMetadata) continue;
            if (!show.Capabilities.Contains("completion", StringComparer.Ordinal)) continue;
            models.Add(new TextModel(taggedModel.Id, taggedModel.Name));
        }
        return models;
    }

    private async Task<ModelInfo> ReadModelInfoAsync(string modelId, LocalModelProviderHttpTransport.Operation operation)
    {
        operation.Token.ThrowIfCancellationRequested();
        using var request = LocalModelProviderHttpTransport.CreateJsonPost("api/show", new { model = modelId });
        using var response = await _transport.SendAsync(request, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(response, modelRequest: true);
        var bytes = await _transport.ReadJsonBodyAsync(response.Content, operation).ConfigureAwait(false);
        using var json = ParseJson(bytes);
        if (json.RootElement.ValueKind != JsonValueKind.Object) throw InvalidResponse();
        if (HasRemoteMetadata(json.RootElement)) return new ModelInfo(true, []);
        var capabilities = json.RootElement.TryGetProperty("capabilities", out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString()! : throw InvalidResponse()).ToArray()
            : throw InvalidResponse();
        return new ModelInfo(false, capabilities);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateRequest(modelId, prompt);
        using var operation = _transport.BeginOperation(cancellationToken);
        var taggedModels = await ReadTagsAsync(operation).ConfigureAwait(false);
        var taggedModel = taggedModels.FirstOrDefault(model => string.Equals(model.Id, modelId, StringComparison.Ordinal));
        if (taggedModel is null) throw new TextModelProviderException(TextModelProviderErrorKind.ModelUnavailable);
        if (taggedModel.HasRemoteMetadata) throw new TextModelProviderException(TextModelProviderErrorKind.ModelNotLocal);
        var modelInfo = await ReadModelInfoAsync(modelId, operation).ConfigureAwait(false);
        if (modelInfo.HasRemoteMetadata || !modelInfo.Capabilities.Contains("completion", StringComparer.Ordinal))
            throw new TextModelProviderException(TextModelProviderErrorKind.ModelNotLocal);

        using var request = LocalModelProviderHttpTransport.CreateJsonPost("api/chat", new
        {
            model = modelId,
            messages = new[] { new { role = "user", content = prompt } },
            stream = true
        }, "application/x-ndjson");
        using var response = await _transport.SendAsync(request, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(response, modelRequest: true);
        var stream = await OpenResponseStreamAsync(response, operation).ConfigureAwait(false);
        using var lineReader = LocalModelProviderHttpTransport.CreateLineReader(stream);
        var sawDone = false;
        var outputCharacters = 0;
        while (true)
        {
            var line = await _transport.ReadLineAsync(lineReader, operation).ConfigureAwait(false);
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (sawDone) throw InvalidResponse();

            using var json = ParseJson(Encoding.UTF8.GetBytes(line));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw InvalidResponse();
            if (root.TryGetProperty("error", out _))
                throw new TextModelProviderException(TextModelProviderErrorKind.RequestRejected);

            var done = root.TryGetProperty("done", out var doneValue) && doneValue.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? doneValue.GetBoolean()
                : throw InvalidResponse();
            if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object &&
                message.TryGetProperty("content", out var content))
            {
                if (content.ValueKind != JsonValueKind.String) throw InvalidResponse();
                var text = content.GetString()!;
                outputCharacters += text.Length;
                if (outputCharacters > MaximumOutputCharacters)
                    throw new TextModelProviderException(TextModelProviderErrorKind.ResponseLimitExceeded);
                if (text.Length > 0) yield return new TextModelTextDelta(text);
            }
            if (done)
            {
                operation.ThrowIfTerminalDeadlineExceeded();
                if (TryGetDoneReason(root, out var doneReason) &&
                    string.Equals(doneReason, "length", StringComparison.Ordinal))
                    throw new TextModelProviderException(TextModelProviderErrorKind.ResponseLimitExceeded);
            }
            sawDone = done;
        }

        operation.ThrowIfTerminalDeadlineExceeded();
        if (!sawDone) throw InvalidResponse();
        yield return new TextModelStreamCompleted();
    }

    /// <summary>Releases the HTTP client owned by this provider.</summary>
    public void Dispose() => _transport.Dispose();

    private async Task<IReadOnlyList<TaggedModel>> ReadTagsAsync(LocalModelProviderHttpTransport.Operation operation)
    {
        using var request = LocalModelProviderHttpTransport.CreateGet("api/tags");
        using var response = await _transport.SendAsync(request, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(response);
        var bytes = await _transport.ReadJsonBodyAsync(response.Content, operation).ConfigureAwait(false);
        using var json = ParseJson(bytes);
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("models", out var modelArray) || modelArray.ValueKind != JsonValueKind.Array ||
            modelArray.GetArrayLength() > MaximumModels)
            throw InvalidResponse();

        var models = new List<TaggedModel>(modelArray.GetArrayLength());
        foreach (var model in modelArray.EnumerateArray())
        {
            if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("model", out var idValue) ||
                idValue.ValueKind != JsonValueKind.String || !model.TryGetProperty("name", out var nameValue) ||
                nameValue.ValueKind != JsonValueKind.String)
                throw InvalidResponse();
            var id = idValue.GetString();
            var name = nameValue.GetString();
            if (string.IsNullOrWhiteSpace(id) || id.Length > 512 || string.IsNullOrWhiteSpace(name) || name.Length > 512)
                throw InvalidResponse();
            if (models.Any(model => string.Equals(model.Id, id, StringComparison.Ordinal))) throw InvalidResponse();
            models.Add(new TaggedModel(id, name, HasRemoteMetadata(model)));
        }
        return models;
    }

    private static bool HasRemoteMetadata(JsonElement model) =>
        model.TryGetProperty("remote_model", out _) || model.TryGetProperty("remote_host", out _);

    private sealed record TaggedModel(string Id, string Name, bool HasRemoteMetadata);
    private sealed record ModelInfo(bool HasRemoteMetadata, IReadOnlyList<string> Capabilities);

    private static async Task<Stream> OpenResponseStreamAsync(HttpResponseMessage response,
        LocalModelProviderHttpTransport.Operation operation)
    {
        try
        {
            return await response.Content.ReadAsStreamAsync(operation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (operation.TimedOut)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.TimedOut);
        }
        catch (HttpRequestException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.ConnectionFailed);
        }
    }

    private static JsonDocument ParseJson(ReadOnlyMemory<byte> bytes)
    {
        try { return JsonDocument.Parse(bytes); }
        catch (JsonException) { throw InvalidResponse(); }
    }

    private static bool TryGetDoneReason(JsonElement root, out string? doneReason)
    {
        doneReason = null;
        if (!root.TryGetProperty("done_reason", out var value) || value.ValueKind != JsonValueKind.String) return false;
        try
        {
            doneReason = value.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            throw InvalidResponse();
        }
    }

    private static void ValidateRequest(string modelId, string prompt)
    {
        if (string.IsNullOrWhiteSpace(modelId) || modelId.Length > 512) throw new ArgumentException("A bounded model identifier is required.", nameof(modelId));
        ArgumentNullException.ThrowIfNull(prompt);
        if (Encoding.UTF8.GetByteCount(prompt) > 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(prompt));
    }

    private static TextModelProviderException InvalidResponse() => new(TextModelProviderErrorKind.InvalidResponse);
}
