using System.Net;

namespace MaiksB.Studio.Infrastructure.Models;

/// <summary>An explicitly configured loopback or narrowly scoped private-LAN IP endpoint and bounded request timeout.</summary>
public sealed record LocalModelProviderProfile
{
    /// <summary>Validates and stores an HTTP base address with a numeric loopback IP literal and per-request timeout.</summary>
    public LocalModelProviderProfile(Uri baseAddress, TimeSpan timeout)
        : this(baseAddress, timeout, allowPrivateLan: false, allowUnencryptedLan: false)
    {
    }

    /// <summary>
    /// Validates an endpoint. Private-LAN use must be explicitly enabled; HTTP on a private LAN additionally
    /// requires a separate acknowledgement because it sends requests without transport encryption.
    /// </summary>
    /// <param name="baseAddress">An origin-only URI with a canonical numeric IP address.</param>
    /// <param name="timeout">The bounded operation timeout.</param>
    /// <param name="allowPrivateLan">Whether this profile is explicitly activated for a private-LAN address.</param>
    /// <param name="allowUnencryptedLan">Whether the caller explicitly accepts cleartext HTTP for this LAN profile.</param>
    public LocalModelProviderProfile(Uri baseAddress, TimeSpan timeout, bool allowPrivateLan, bool allowUnencryptedLan = false)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri || baseAddress.Port is < 1 or > 65535 ||
            baseAddress.UserInfo.Length != 0 || baseAddress.Query.Length != 0 ||
            baseAddress.Fragment.Length != 0 || baseAddress.AbsolutePath != "/" || !HasOriginOnlyOriginal(baseAddress))
            throw new ArgumentException("A provider requires an origin-only IP endpoint without credentials.", nameof(baseAddress));

        var loopback = IsExplicitLoopback(baseAddress);
        var privateLan = allowPrivateLan && IsExplicitPrivateLan(baseAddress);
        if (loopback)
        {
            if (!string.Equals(baseAddress.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) || allowPrivateLan || allowUnencryptedLan)
                throw new ArgumentException("The default loopback profile must remain numeric HTTP without LAN options.", nameof(baseAddress));
        }
        else if (!privateLan || (string.Equals(baseAddress.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && !allowUnencryptedLan) ||
                 (!string.Equals(baseAddress.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                  !string.Equals(baseAddress.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("A LAN provider requires an explicitly enabled private numeric IP; HTTP also requires cleartext acknowledgement.", nameof(baseAddress));
        }
        else if (allowUnencryptedLan && !string.Equals(baseAddress.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Cleartext acknowledgement applies only to HTTP LAN profiles.", nameof(baseAddress));
        }

        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(timeout), "The local provider timeout must be positive and no longer than five minutes.");

        BaseAddress = new Uri(baseAddress.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
        Timeout = timeout;
        IsPrivateLan = privateLan;
        Address = IPAddress.Parse(baseAddress.DnsSafeHost);
    }

    /// <summary>Gets the validated endpoint base address.</summary>
    public Uri BaseAddress { get; }

    /// <summary>Gets whether this immutable profile targets an explicitly enabled private-LAN address.</summary>
    public bool IsPrivateLan { get; }

    internal IPAddress Address { get; }

    /// <summary>Gets the total timeout for each provider operation.</summary>
    public TimeSpan Timeout { get; }

    internal static bool IsExplicitLoopback(Uri uri)
    {
        return TryGetCanonicalAddress(uri, out var address) && IPAddress.IsLoopback(address);
    }

    internal static bool IsExplicitPrivateLan(Uri uri)
    {
        if (!TryGetCanonicalAddress(uri, out var address) || IPAddress.IsLoopback(address) || address.IsIPv4MappedToIPv6)
            return false;

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            return bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) || (bytes[0] == 192 && bytes[1] == 168);

        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 &&
               (bytes[0] & 0xfe) == 0xfc;
    }

    private static bool TryGetCanonicalAddress(Uri uri, out IPAddress address)
    {
        var host = uri.DnsSafeHost;
        address = IPAddress.None;
        if (host.Contains('%') || !IPAddress.TryParse(host, out var parsed))
            return false;
        address = parsed;
        return string.Equals(host, parsed.ToString(), StringComparison.Ordinal) && HasCanonicalAuthorityHost(uri, host, parsed);
    }

    private static bool HasCanonicalAuthorityHost(Uri uri, string host, IPAddress address)
    {
        var original = uri.OriginalString;
        var schemeEnd = original.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return false;
        var authorityStart = schemeEnd + 3;
        var authorityEnd = original.IndexOf('/', authorityStart);
        if (authorityEnd < 0) authorityEnd = original.Length;
        var authority = original[authorityStart..authorityEnd];
        var canonicalHost = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{host}]" : host;
        if (string.Equals(authority, canonicalHost, StringComparison.Ordinal))
            return uri.IsDefaultPort;
        if (!authority.StartsWith(canonicalHost + ":", StringComparison.Ordinal))
            return false;
        var portText = authority[(canonicalHost.Length + 1)..];
        return int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) &&
               port == uri.Port && string.Equals(portText, port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static bool HasOriginOnlyOriginal(Uri uri)
    {
        var original = uri.OriginalString;
        var schemeEnd = original.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return false;
        var slash = original.IndexOf('/', schemeEnd + 3);
        return slash < 0 || slash == original.Length - 1;
    }
}
