namespace Core.Infrastructure.Security;

public sealed class SecurityHeadersMiddleware(RequestDelegate next, SecurityHeadersOptions options)
{
  private readonly RequestDelegate _next = next;
  private readonly SecurityHeadersOptions _options = options;

  public async Task InvokeAsync(HttpContext context)
  {
    if (_options.Enabled)
    {
      context.Response.OnStarting(() =>
      {
        // Safe defaults for an API.
        context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
        context.Response.Headers.TryAdd("X-Frame-Options", "DENY");
        context.Response.Headers.TryAdd("Referrer-Policy", "no-referrer");
        // HSTS should only be enabled when you serve HTTPS for real (usually via reverse proxy).
        return Task.CompletedTask;
      });
    }

    await _next(context);
  }
}

