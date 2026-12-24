namespace MaiksB.Studio.Core.Models;

/// <summary>Describes a selectable text-generation model without provider-specific metadata.</summary>
/// <param name="Id">Opaque identifier understood only by its provider.</param>
/// <param name="DisplayName">The provider-reported label; consumers must render it as text.</param>
public sealed record TextModel(string Id, string DisplayName);

/// <summary>Connection status returned by a prompt-free provider check.</summary>
/// <param name="IsAvailable">Whether the explicitly configured provider answered successfully.</param>
/// <param name="ModelCount">Number of models reported during the prompt-free check; this may include non-chat models.</param>
public sealed record TextModelProviderStatus(bool IsAvailable, int ModelCount);

/// <summary>Classifies expected, user-safe provider failures without carrying response or prompt text.</summary>
public enum TextModelProviderErrorKind
{
    /// <summary>The explicitly configured local endpoint could not be reached.</summary>
    ConnectionFailed,
    /// <summary>The operation exceeded its configured timeout.</summary>
    TimedOut,
    /// <summary>The provider rejected the request or returned a protocol-level error.</summary>
    RequestRejected,
    /// <summary>The selected model is no longer available.</summary>
    ModelUnavailable,
    /// <summary>The selected model is not approved for local inference.</summary>
    ModelNotLocal,
    /// <summary>The provider response did not satisfy the expected protocol.</summary>
    InvalidResponse,
    /// <summary>A configured response bound was exceeded.</summary>
    ResponseLimitExceeded
}

/// <summary>An expected provider failure that deliberately excludes endpoint, prompt, and raw server text.</summary>
public sealed class TextModelProviderException : Exception
{
    /// <summary>Creates a provider failure with its safe category only.</summary>
    public TextModelProviderException(TextModelProviderErrorKind kind)
        : base(kind switch
        {
            TextModelProviderErrorKind.ConnectionFailed => "The local model provider could not be reached.",
            TextModelProviderErrorKind.TimedOut => "The local model provider timed out.",
            TextModelProviderErrorKind.RequestRejected => "The local model provider rejected the request.",
            TextModelProviderErrorKind.ModelUnavailable => "The selected model is unavailable.",
            TextModelProviderErrorKind.ModelNotLocal => "The selected model is not approved for local inference.",
            TextModelProviderErrorKind.InvalidResponse => "The local model provider returned an invalid response.",
            TextModelProviderErrorKind.ResponseLimitExceeded => "The local model provider response exceeded its limit.",
            _ => "The local model provider failed."
        })
    {
        Kind = kind;
    }

    /// <summary>Gets the stable safe failure category.</summary>
    public TextModelProviderErrorKind Kind { get; }
}

/// <summary>A provider-neutral text stream event.</summary>
public abstract record TextModelStreamEvent;

/// <summary>A single user-facing text fragment; reasoning and tool payloads are not represented.</summary>
/// <param name="Text">The exact text fragment.</param>
public sealed record TextModelTextDelta(string Text) : TextModelStreamEvent;

/// <summary>The provider reported its explicit terminal success event.</summary>
public sealed record TextModelStreamCompleted : TextModelStreamEvent;

/// <summary>Provider-neutral operations needed by a later chat caller.</summary>
public interface ITextModelProvider
{
    /// <summary>Gets a stable, provider-neutral registration key.</summary>
    string ProviderId { get; }

    /// <summary>Checks the explicitly configured local endpoint without sending a prompt.</summary>
    Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken);

    /// <summary>Lists models suitable for text generation without sending a prompt.</summary>
    Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken);

    /// <summary>Streams user-facing text and requires an explicit terminal completion event.</summary>
    IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt, CancellationToken cancellationToken);
}

/// <summary>Creates a new immutable provider instance for one explicitly selected private-LAN endpoint.</summary>
public interface IPrivateLanTextModelProviderFactory
{
    /// <summary>
    /// Creates an independent provider bound to a numeric private-LAN endpoint. HTTP requires explicit
    /// acknowledgement; implementations must retain their normal TLS validation for HTTPS.
    /// </summary>
    ITextModelProvider CreatePrivateLanProvider(Uri baseAddress, bool acknowledgeUnencryptedHttp);
}

/// <summary>Resolves registered providers without making the shared caller depend on a concrete provider.</summary>
public sealed class TextModelProviderCatalog
{
    private readonly IReadOnlyDictionary<string, ITextModelProvider> _providers;

    /// <summary>Creates a catalog from providers supplied by host registration.</summary>
    public TextModelProviderCatalog(IEnumerable<ITextModelProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        var map = new Dictionary<string, ITextModelProvider>(StringComparer.Ordinal);
        foreach (var provider in providers)
        {
            ArgumentNullException.ThrowIfNull(provider);
            if (string.IsNullOrWhiteSpace(provider.ProviderId) || provider.ProviderId.Length > 64)
                throw new ArgumentException("Provider identifiers must be non-empty and bounded.", nameof(providers));
            if (!map.TryAdd(provider.ProviderId, provider))
                throw new ArgumentException("Provider identifiers must be unique.", nameof(providers));
        }
        _providers = map;
    }

    /// <summary>Gets the registered providers in deterministic identifier order.</summary>
    public IReadOnlyList<ITextModelProvider> Providers => _providers.Values.OrderBy(provider => provider.ProviderId, StringComparer.Ordinal).ToArray();

    /// <summary>Finds a provider by its stable registration key.</summary>
    public bool TryGetProvider(string providerId, out ITextModelProvider? provider) => _providers.TryGetValue(providerId, out provider);

    /// <summary>Creates a fresh provider instance from a registered adapter's private-LAN profile capability.</summary>
    public ITextModelProvider CreatePrivateLanProvider(string providerId, Uri baseAddress, bool acknowledgeUnencryptedHttp)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!TryGetProvider(providerId, out var registered) || registered is not IPrivateLanTextModelProviderFactory factory)
            throw new ArgumentException("The selected provider does not support explicit private-LAN profiles.", nameof(providerId));
        var created = factory.CreatePrivateLanProvider(baseAddress, acknowledgeUnencryptedHttp);
        if (created is null || !string.Equals(created.ProviderId, providerId, StringComparison.Ordinal))
        {
            if (created is IDisposable disposable) disposable.Dispose();
            throw new InvalidOperationException("The private-LAN provider factory returned an invalid provider identity.");
        }
        return created;
    }

    /// <summary>Creates a separate immutable catalog replacing one provider for a single request scope.</summary>
    public TextModelProviderCatalog WithProvider(ITextModelProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!_providers.ContainsKey(provider.ProviderId))
            throw new ArgumentException("A replacement provider must match an existing catalog identity.", nameof(provider));
        return new TextModelProviderCatalog(_providers.Values.Where(existing =>
            !string.Equals(existing.ProviderId, provider.ProviderId, StringComparison.Ordinal)).Append(provider));
    }
}
