using System.Runtime.CompilerServices;
using System.Text;

namespace MaiksB.Studio.Core.Models;

/// <summary>UI-independent events produced by one explicitly selected text-model request.</summary>
public abstract record TextModelRequestEvent;

/// <summary>A provider stream event, using the existing provider-neutral delta and completion contract.</summary>
public sealed record TextModelRequestStreamEvent(TextModelStreamEvent StreamEvent) : TextModelRequestEvent;

/// <summary>The request was rejected before contacting a provider because selection or input was invalid.</summary>
public sealed record TextModelRequestRejected : TextModelRequestEvent;

/// <summary>The selected provider returned a safe categorized failure.</summary>
public sealed record TextModelRequestFailed(TextModelProviderErrorKind Kind) : TextModelRequestEvent;

/// <summary>The provider stream ended without its explicit terminal success event.</summary>
public sealed record TextModelRequestEndedEarly : TextModelRequestEvent;

/// <summary>The request was cancelled; provider cancellation is cooperative and is not a hard-stop guarantee.</summary>
public sealed record TextModelRequestCancelled : TextModelRequestEvent;

/// <summary>Runs one transient text request against an explicitly selected registered provider and model.</summary>
public sealed class StreamTextModelRequest
{
    /// <summary>Maximum UTF-8 size of one caller-supplied prompt.</summary>
    public const int MaximumPromptUtf8Bytes = 16 * 1024;
    /// <summary>Maximum UTF-8 size of text deltas accepted from one request.</summary>
    public const int MaximumResponseUtf8Bytes = 64 * 1024;
    /// <summary>Maximum length of the provider-specific selected model identifier.</summary>
    public const int MaximumModelIdLength = 256;

    private readonly TextModelProviderCatalog _catalog;

    /// <summary>Creates the request runner using providers already registered by the host.</summary>
    public StreamTextModelRequest(TextModelProviderCatalog catalog) =>
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    /// <summary>
    /// Streams one explicit prompt to the named registered provider and model. No provider or model is
    /// selected automatically, and no input or output is persisted.
    /// </summary>
    /// <param name="providerId">The exact stable identifier of a registered provider.</param>
    /// <param name="modelId">The exact provider-specific model identifier selected by the caller.</param>
    /// <param name="prompt">The explicitly supplied prompt, limited to <see cref="MaximumPromptUtf8Bytes"/> UTF-8 bytes.</param>
    /// <param name="cancellationToken">Cooperatively cancels the provider request; this does not guarantee a hard stop.</param>
    /// <returns>Deltas followed by exactly one event describing the terminal result.</returns>
    public async IAsyncEnumerable<TextModelRequestEvent> ExecuteAsync(string? providerId, string? modelId,
        string? prompt, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            yield return new TextModelRequestCancelled();
            yield break;
        }

        if (string.IsNullOrWhiteSpace(providerId) || !_catalog.TryGetProvider(providerId, out var provider) ||
            string.IsNullOrWhiteSpace(modelId) || modelId.Length > MaximumModelIdLength ||
            string.IsNullOrWhiteSpace(prompt) || Encoding.UTF8.GetByteCount(prompt) > MaximumPromptUtf8Bytes)
        {
            yield return new TextModelRequestRejected();
            yield break;
        }

        IAsyncEnumerator<TextModelStreamEvent>? stream = null;
        Exception? setupError = null;
        try
        {
            stream = provider!.StreamAsync(modelId, prompt, cancellationToken).GetAsyncEnumerator(cancellationToken);
        }
        catch (Exception error)
        {
            setupError = error;
        }

        if (setupError is not null)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield return new TextModelRequestCancelled();
                yield break;
            }
            yield return ToFailure(setupError);
            yield break;
        }

        var bytesEmitted = 0;
        try
        {
            while (true)
            {
                bool hasNext = false;
                TextModelStreamEvent? streamEvent = null;
                Exception? readError = null;
                try
                {
                    hasNext = await stream!.MoveNextAsync().ConfigureAwait(false);
                    if (hasNext) streamEvent = stream.Current;
                }
                catch (Exception error)
                {
                    readError = error;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    yield return new TextModelRequestCancelled();
                    yield break;
                }
                if (readError is not null)
                {
                    yield return ToFailure(readError);
                    yield break;
                }
                if (!hasNext) break;

                switch (streamEvent)
                {
                    case TextModelTextDelta delta when !string.IsNullOrEmpty(delta.Text):
                        var deltaBytes = Encoding.UTF8.GetByteCount(delta.Text);
                        if (deltaBytes > MaximumResponseUtf8Bytes - bytesEmitted)
                        {
                            yield return new TextModelRequestFailed(TextModelProviderErrorKind.ResponseLimitExceeded);
                            yield break;
                        }
                        bytesEmitted += deltaBytes;
                        yield return new TextModelRequestStreamEvent(delta);
                        break;
                    case TextModelTextDelta:
                        break;
                    case TextModelStreamCompleted:
                        yield return new TextModelRequestStreamEvent(streamEvent);
                        yield break;
                    default:
                        yield return new TextModelRequestFailed(TextModelProviderErrorKind.InvalidResponse);
                        yield break;
                }
            }

            yield return new TextModelRequestEndedEarly();
        }
        finally
        {
            if (stream is not null)
            {
                try { await stream.DisposeAsync().ConfigureAwait(false); }
                catch { /* The terminal outcome reflects stream events; disposal cannot retroactively change them. */ }
            }
        }
    }

    private static TextModelRequestFailed ToFailure(Exception error) => error is TextModelProviderException providerError
        ? new TextModelRequestFailed(providerError.Kind)
        : new TextModelRequestFailed(TextModelProviderErrorKind.InvalidResponse);
}
