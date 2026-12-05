using System.Net;
using System.Net.Sockets;

namespace Nebula.Core.Safety;

/// <summary>
/// Shared policy for outbound research URLs. It rejects non-HTTP schemes,
/// loopback/private/link-local/metadata addresses and enforces optional host
/// allow/block lists. Callers that fetch the URL should also use an HTTP client
/// that does not follow redirects to non-public hosts.
/// </summary>
public static class PublicUrlPolicy
{
    private static readonly string[] AlwaysBlockedHostSuffixes =
    [
        "localhost",
        ".localhost",
        ".local",
        ".internal",
        "metadata.google.internal"
    ];

    public static bool TryValidateHttpUri(
        string? value,
        out Uri uri,
        out string reason)
    {
        uri = null!;
        reason = string.Empty;

        if (string.IsNullOrWhiteSpace(value) ||
            !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp &&
             parsed.Scheme != Uri.UriSchemeHttps))
        {
            reason = "Only absolute HTTP/HTTPS URLs are allowed.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(parsed.UserInfo))
        {
            reason = "URLs with embedded credentials are not allowed.";
            return false;
        }

        var host = parsed.Host.TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host) ||
            IsAlwaysBlockedHost(host) ||
            IPAddress.TryParse(host, out var address) && !IsPublicAddress(address))
        {
            reason = "Local, private, link-local and metadata addresses are blocked.";
            return false;
        }

        uri = parsed;
        return true;
    }

    public static bool IsHostAllowed(
        Uri uri,
        IEnumerable<string>? allowedHosts,
        IEnumerable<string>? blockedHosts)
    {
        var host = uri.Host.TrimEnd('.');
        if (IsAlwaysBlockedHost(host))
        {
            return false;
        }

        if (MatchesAnyHost(host, blockedHosts))
        {
            return false;
        }

        var allowed = NormalizeHosts(allowedHosts);
        return allowed.Count == 0 || MatchesAnyHost(host, allowed);
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                return IsPublicAddress(address.MapToIPv4());
            }

            if (address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.IPv6None) ||
                address.Equals(IPAddress.IPv6Loopback) ||
                address.IsIPv6LinkLocal ||
                address.IsIPv6SiteLocal ||
                address.IsIPv6Multicast)
            {
                return false;
            }

            var v6 = address.GetAddressBytes();
            // Unique local addresses (fc00::/7).
            if ((v6[0] & 0xFE) == 0xFC)
            {
                return false;
            }

            // Deprecated site-local and IPv4-compatible/translated ranges.
            if (v6[0] == 0xFE && (v6[1] & 0xC0) == 0xC0)
            {
                return false;
            }

            return true;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return !(bytes[0] == 0 ||
                 bytes[0] == 10 ||
                 bytes[0] == 127 ||
                 (bytes[0] == 169 && bytes[1] == 254) ||
                 (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                 (bytes[0] == 192 && bytes[1] == 168) ||
                 (bytes[0] == 100 && bytes[1] is >= 64 and <= 127) ||
                 (bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 0) ||
                 (bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 2) ||
                 (bytes[0] == 198 && bytes[1] is 18 or 19) ||
                 (bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100) ||
                 (bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113) ||
                 bytes[0] >= 224);
    }

    /// <summary>
    /// Validates the literal URL and, for hostnames, resolves DNS and rejects the
    /// URL when any resolved address is not public. DNS failures are treated as
    /// inconclusive (the subsequent fetch will fail) rather than blocking
    /// legitimate offline tests.
    /// </summary>
    public static async Task<(bool IsAllowed, string Reason)> ValidateAsync(
        string? value,
        IEnumerable<string>? allowedHosts,
        IEnumerable<string>? blockedHosts,
        CancellationToken cancellationToken = default)
    {
        if (!TryValidateHttpUri(value, out var uri, out var reason))
        {
            return (false, reason);
        }

        if (!IsHostAllowed(uri, allowedHosts, blockedHosts))
        {
            return (false, "The URL host is not allowed by the research allowlist.");
        }

        if (IPAddress.TryParse(uri.Host, out _))
        {
            return (true, string.Empty);
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(
                uri.DnsSafeHost,
                cancellationToken);
            if (addresses.Length == 0)
            {
                return (true, string.Empty);
            }

            if (addresses.Any(address => !IsPublicAddress(address)))
            {
                return (false, "The URL hostname resolves to a private or link-local address.");
            }
        }
        catch (SocketException)
        {
            // The fetch will surface the DNS failure with a clearer error.
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }

        return (true, string.Empty);
    }

    private static bool IsAlwaysBlockedHost(string host)
    {
        return AlwaysBlockedHostSuffixes.Any(suffix =>
            suffix.StartsWith('.')
                ? host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                : host.Equals(suffix, StringComparison.OrdinalIgnoreCase) ||
                  host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesAnyHost(
        string host,
        IEnumerable<string>? hosts)
    {
        var normalized = NormalizeHosts(hosts);
        return normalized.Any(candidate =>
            host.Equals(candidate, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + candidate, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> NormalizeHosts(IEnumerable<string>? hosts)
    {
        return hosts?
            .SelectMany(value => value.Split(
                [',', ';', ' '],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(value => value.Trim().TrimEnd('.').ToLowerInvariant())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
    }
}
