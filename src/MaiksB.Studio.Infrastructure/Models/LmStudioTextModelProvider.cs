using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Models;

namespace MaiksB.Studio.Infrastructure.Models;

/// <summary>LM Studio adapter using its native model-list and named SSE chat endpoints.</summary>
public sealed class LmStudioTextModelProvider : ITextModelProvider, IPrivateLanTextModelProviderFactory, IDisposable
{
    private const int MaximumModels = 128;
    private const int MaximumOutputCharacters = 2 * 1024 * 1024;
    private readonly LocalModelProviderHttpTransport _transport;
    private readonly TimeSpan _timeout;

    /// <summary>Creates an adapter for the explicitly supplied loopback endpoint.</summary>
    public LmStudioTextModelProvider(LocalModelProviderProfile profile)
    {
        _timeout = profile?.Timeout ?? throw new ArgumentNullException(nameof(profile));
        _transport = new LocalModelProviderHttpTransport(profile);
    }

    internal LmStudioTextModelProvider(LocalModelProviderProfile profile, HttpMessageHandler handler)
    {
        _timeout = profile?.Timeout ?? throw new ArgumentNullException(nameof(profile));
        _transport = new LocalModelProviderHttpTransport(profile, handler);
    }

    /// <inheritdoc />
    public string ProviderId => "lm-studio";

    /// <inheritdoc />
    public ITextModelProvider CreatePrivateLanProvider(Uri baseAddress, bool acknowledgeUnencryptedHttp) =>
        new LmStudioTextModelProvider(new LocalModelProviderProfile(baseAddress, _timeout,
            allowPrivateLan: true, allowUnencryptedLan: acknowledgeUnencryptedHttp));

    /// <inheritdoc />
    public async Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken)
    {
        using var operation = _transport.BeginOperation(cancellationToken);
        var models = await ReadModelsAsync(operation).ConfigureAwait(false);
        return new TextModelProviderStatus(IsAvailable: true, ModelCount: models.TotalCount);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken)
    {
        using var operation = _transport.BeginOperation(cancellationToken);
        return (await ReadModelsAsync(operation).ConfigureAwait(false)).ChatModels;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateRequest(modelId, prompt);
        using var operation = _transport.BeginOperation(cancellationToken);
        using var request = LocalModelProviderHttpTransport.CreateJsonPost("api/v1/chat", new
        {
            model = modelId,
            input = prompt,
            stream = true,
            store = false
        }, "text/event-stream");
        using var response = await _transport.SendAsync(request, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(response, modelRequest: true);
        var stream = await OpenResponseStreamAsync(response, operation).ConfigureAwait(false);
        using var lineReader = LocalModelProviderHttpTransport.CreateLineReader(stream);
        var eventReader = new SseEventReader(lineReader, _transport, operation);
        var sawStart = false;
        var sawEnd = false;
        var outputCharacters = 0;
        while (true)
        {
            var serverEvent = await eventReader.ReadAsync().ConfigureAwait(false);
            if (serverEvent is null) break;
            if (sawEnd) throw InvalidResponse();
            using var json = ParseJson(Encoding.UTF8.GetBytes(serverEvent.Data));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeValue) ||
                typeValue.ValueKind != JsonValueKind.String || !string.Equals(typeValue.GetString(), serverEvent.Name, StringComparison.Ordinal))
                throw InvalidResponse();

            switch (serverEvent.Name)
            {
                case "chat.start":
                    if (sawStart) throw InvalidResponse();
                    sawStart = true;
                    break;
                case "error":
                    throw new TextModelProviderException(TextModelProviderErrorKind.RequestRejected);
                case "message.delta":
                    if (!sawStart || !root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
                        throw InvalidResponse();
                    var text = content.GetString()!;
                    outputCharacters += text.Length;
                    if (outputCharacters > MaximumOutputCharacters)
                        throw new TextModelProviderException(TextModelProviderErrorKind.ResponseLimitExceeded);
                    if (text.Length > 0) yield return new TextModelTextDelta(text);
                    break;
                case "chat.end":
                    if (!sawStart || !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
                        throw InvalidResponse();
                    sawEnd = true;
                    break;
                case "model_load.start":
                case "model_load.progress":
                case "model_load.end":
                case "prompt_processing.start":
                case "prompt_processing.progress":
                case "prompt_processing.end":
                case "reasoning.start":
                case "reasoning.delta":
                case "reasoning.end":
                case "message.start":
                case "message.end":
                    if (!sawStart) throw InvalidResponse();
                    break;
                case "tool_call.start":
                case "tool_call.arguments":
                case "tool_call.success":
                case "tool_call.failure":
                    throw new TextModelProviderException(TextModelProviderErrorKind.RequestRejected);
                default:
                    throw InvalidResponse();
            }
        }

        if (!sawEnd) throw InvalidResponse();
        yield return new TextModelStreamCompleted();
    }

    /// <summary>Releases the HTTP client owned by this provider.</summary>
    public void Dispose() => _transport.Dispose();

    private async Task<(IReadOnlyList<TextModel> ChatModels, int TotalCount)> ReadModelsAsync(
        LocalModelProviderHttpTransport.Operation operation)
    {
        using var request = LocalModelProviderHttpTransport.CreateGet("api/v1/models");
        using var response = await _transport.SendAsync(request, operation).ConfigureAwait(false);
        LocalModelProviderHttpTransport.EnsureSuccess(response);
        var bytes = await _transport.ReadJsonBodyAsync(response.Content, operation).ConfigureAwait(false);
        using var json = ParseJson(bytes);
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("models", out var array) || array.ValueKind != JsonValueKind.Array ||
            array.GetArrayLength() > MaximumModels)
            throw InvalidResponse();

        var chatModels = new List<TextModel>();
        foreach (var model in array.EnumerateArray())
        {
            if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                throw InvalidResponse();
            if (!string.Equals(type.GetString(), "llm", StringComparison.Ordinal)) continue;
            if (!model.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String ||
                !model.TryGetProperty("display_name", out var name) || name.ValueKind != JsonValueKind.String)
                throw InvalidResponse();
            var id = key.GetString();
            var displayName = name.GetString();
            if (string.IsNullOrWhiteSpace(id) || id.Length > 512 || string.IsNullOrWhiteSpace(displayName) || displayName.Length > 512)
                throw InvalidResponse();
            chatModels.Add(new TextModel(id, displayName));
        }
        return (chatModels, array.GetArrayLength());
    }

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

    private static void ValidateRequest(string modelId, string prompt)
    {
        if (string.IsNullOrWhiteSpace(modelId) || modelId.Length > 512) throw new ArgumentException("A bounded model identifier is required.", nameof(modelId));
        ArgumentNullException.ThrowIfNull(prompt);
        if (Encoding.UTF8.GetByteCount(prompt) > 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(prompt));
    }

    private static TextModelProviderException InvalidResponse() => new(TextModelProviderErrorKind.InvalidResponse);

    private sealed class SseEventReader(BoundedLineReader lineReader, LocalModelProviderHttpTransport transport,
        LocalModelProviderHttpTransport.Operation operation)
    {
        internal async Task<ServerEvent?> ReadAsync()
        {
            string? eventName = null;
            var data = new StringBuilder();
            while (true)
            {
                var line = await transport.ReadLineAsync(lineReader, operation).ConfigureAwait(false);
                if (line is null)
                {
                    if (eventName is not null || data.Length > 0) throw InvalidResponse();
                    return null;
                }
                if (line.Length == 0)
                {
                    if (eventName is null && data.Length == 0) continue;
                    return CreateEvent(eventName, data);
                }
                if (line[0] == ':') continue;
                if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    if (eventName is not null) throw InvalidResponse();
                    eventName = line[6..].Trim();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (data.Length > 0) data.Append('\n');
                    data.Append(line[5..].TrimStart());
                    if (data.Length > LocalModelProviderHttpTransport.MaxStreamLineCharacters)
                        throw new TextModelProviderException(TextModelProviderErrorKind.ResponseLimitExceeded);
                }
            }
        }

        private static ServerEvent CreateEvent(string? eventName, StringBuilder data)
        {
            if (string.IsNullOrWhiteSpace(eventName) || data.Length == 0) throw InvalidResponse();
            return new ServerEvent(eventName, data.ToString());
        }
    }

    private sealed record ServerEvent(string Name, string Data);
}
