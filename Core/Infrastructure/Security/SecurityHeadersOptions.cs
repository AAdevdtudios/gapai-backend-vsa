namespace Core.Infrastructure.Security;

public sealed class SecurityHeadersOptions
{
  public bool Enabled { get; set; } = true;
  public bool ForceHttpsRedirect { get; set; } = false;
}

