using System.IO;

namespace Core.Shared.Contracts;

public static class LibraryUrlPolicy
{
  private static readonly HashSet<string> AllowedWebExtensions = new(StringComparer.OrdinalIgnoreCase)
  {
    "",
    ".html",
    ".htm",
    ".php",
    ".aspx",
    ".jsp",
    ".pdf"
  };

  public static bool IsValidHttpUrl(string? url, out Uri? uri)
  {
    uri = null;
    if (string.IsNullOrWhiteSpace(url))
    {
      return false;
    }

    if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
    {
      return false;
    }

    if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
      return false;
    }

    if (string.IsNullOrWhiteSpace(parsed.Host) || !parsed.Host.Contains('.'))
    {
      return false;
    }

    uri = parsed;
    return true;
  }

  public static bool IsAllowedLibraryUrl(string? url)
  {
    if (!IsValidHttpUrl(url, out var uri) || uri is null)
    {
      return false;
    }

    var lowered = uri.ToString().ToLowerInvariant();
    if (lowered.Contains(".epub"))
    {
      return false;
    }

    var ext = Path.GetExtension(uri.AbsolutePath);
    return AllowedWebExtensions.Contains(ext);
  }

  public static bool IsAllowedDocsUrl(string? url)
  {
    if (!IsValidHttpUrl(url, out var uri) || uri is null)
    {
      return false;
    }

    var ext = Path.GetExtension(uri.AbsolutePath);
    return string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase);
  }
}
