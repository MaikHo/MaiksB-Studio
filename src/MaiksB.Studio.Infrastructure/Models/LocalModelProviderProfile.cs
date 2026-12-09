using System.Net;

namespace MaiksB.Studio.Infrastructure.Models;

/// <summary>An explicitly selected loopback endpoint and bounded request timeout.</summary>
public sealed record LocalModelProviderProfile
{
    /// <summary>Validates and stores a local HTTP base address and per-request timeout.</summary>
    public LocalModelProviderProfile(Uri baseAddress, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri || !string.Equals(baseAddress.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            !IsExplicitLoopback(baseAddress) || baseAddress.UserInfo.Length != 0 || baseAddress.Query.Length != 0 ||
            baseAddress.Fragment.Length != 0 || baseAddress.AbsolutePath != "/")
            throw new ArgumentException("A local provider requires an explicit HTTP loopback base address without path or credentials.", nameof(baseAddress));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(timeout), "The local provider timeout must be positive and no longer than five minutes.");

        BaseAddress = new Uri(baseAddress.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
        Timeout = timeout;
    }

    /// <summary>Gets the validated HTTP loopback base address.</summary>
    public Uri BaseAddress { get; }

    /// <summary>Gets the total timeout for each provider operation.</summary>
    public TimeSpan Timeout { get; }

    internal static bool IsExplicitLoopback(Uri uri)
    {
        if (IPAddress.TryParse(uri.Host, out var address)) return IPAddress.IsLoopback(address);
        return string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
    }
}
