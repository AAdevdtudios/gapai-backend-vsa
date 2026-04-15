namespace Core.Infrastructure.Security;

public sealed class OutboundRequestOptions
{
  // When true, block requests to localhost/private/link-local/etc. This prevents SSRF.
  public bool BlockPrivateNetwork { get; set; } = true;

  // Max redirects to follow (we disable auto-redirect and follow manually with checks).
  public int MaxRedirects { get; set; } = 3;
}

