using System.Net;
using System.Net.Sockets;

namespace Core.Infrastructure.Security;

// Centralized outbound URL validation to reduce SSRF risk.
public sealed class OutboundRequestPolicy(OutboundRequestOptions options, ILogger<OutboundRequestPolicy> logger)
{
  private readonly OutboundRequestOptions _options = options;
  private readonly ILogger<OutboundRequestPolicy> _logger = logger;

  public bool TryValidate(string rawUrl, out Uri uri, out string error)
  {
    uri = default!;
    error = string.Empty;

    if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsed))
    {
      error = "Invalid URL.";
      return false;
    }

    if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
      error = "Only http/https URLs are allowed.";
      return false;
    }

    if (string.IsNullOrWhiteSpace(parsed.Host))
    {
      error = "Invalid URL host.";
      return false;
    }

    if (!_options.BlockPrivateNetwork)
    {
      uri = parsed;
      return true;
    }

    if (IsClearlyLocalHostName(parsed.Host))
    {
      error = "Localhost URLs are not allowed.";
      return false;
    }

    try
    {
      var addresses = Dns.GetHostAddresses(parsed.Host);
      if (addresses is null || addresses.Length == 0)
      {
        error = "DNS lookup failed.";
        return false;
      }

      // Block if any resolved IP is private/loopback/link-local/etc.
      foreach (var ip in addresses)
      {
        if (IsBlockedIp(ip))
        {
          error = "URL host resolves to a private or local network address (blocked).";
          return false;
        }
      }
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "DNS lookup failed while validating outbound URL host");
      error = "DNS lookup failed.";
      return false;
    }

    uri = parsed;
    return true;
  }

  public bool TryValidateRedirect(Uri baseUri, string location, out Uri next, out string error)
  {
    next = default!;
    error = string.Empty;

    if (!Uri.TryCreate(baseUri, location, out var candidate))
    {
      error = "Invalid redirect URL.";
      return false;
    }

    return TryValidate(candidate.ToString(), out next, out error);
  }

  private static bool IsClearlyLocalHostName(string host)
  {
    if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    if (host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    // Common dev LAN hostnames (e.g. Mac "My-Mac.local")
    if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    return false;
  }

  private static bool IsBlockedIp(IPAddress ip)
  {
    if (IPAddress.IsLoopback(ip))
    {
      return true;
    }

    if (ip.AddressFamily == AddressFamily.InterNetwork)
    {
      var b = ip.GetAddressBytes();

      // 10.0.0.0/8
      if (b[0] == 10) return true;
      // 127.0.0.0/8
      if (b[0] == 127) return true;
      // 169.254.0.0/16 (link-local)
      if (b[0] == 169 && b[1] == 254) return true;
      // 172.16.0.0/12
      if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
      // 192.168.0.0/16
      if (b[0] == 192 && b[1] == 168) return true;
      // 100.64.0.0/10 (carrier-grade NAT)
      if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
      // 0.0.0.0/8
      if (b[0] == 0) return true;
      // 224.0.0.0/4 multicast
      if (b[0] >= 224) return true;
    }
    else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
    {
      if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal)
      {
        return true;
      }

      // fc00::/7 unique local, fe80::/10 handled above, ::1 loopback handled by IsLoopback
      var b = ip.GetAddressBytes();
      if ((b[0] & 0xFE) == 0xFC)
      {
        return true;
      }
    }

    return false;
  }
}

