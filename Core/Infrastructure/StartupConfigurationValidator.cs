using Microsoft.Extensions.Logging;

namespace Core.Infrastructure;

public static class StartupConfigurationValidator
{
  public static void LogWarnings(WebApplication app)
  {
    var mode = app.Services.GetService<AppModeOptions>()?.Mode ?? "dev";
    var isProdMode = app.Services.GetService<AppModeOptions>()?.IsProd ?? false;

    if (!string.Equals(mode, "dev", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(mode, "prod", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(mode, "production", StringComparison.OrdinalIgnoreCase))
    {
      app.Logger.LogWarning("APP_MODE is '{Mode}'. Expected 'dev' or 'prod'.", mode);
    }

    // Only warn loudly on prod mode; keep dev/test friction low.
    if (!isProdMode)
    {
      return;
    }

    void WarnIf(string key, bool condition, string message)
    {
      if (condition)
      {
        app.Logger.LogWarning("{Message} ({Key}={Value})", message, key, app.Configuration[key]);
      }
    }

    var jwtSigningKey = app.Configuration["JWT_SIGNING_KEY"] ?? string.Empty;
    WarnIf("JWT_SIGNING_KEY",
      string.IsNullOrWhiteSpace(jwtSigningKey) || jwtSigningKey.Contains("REPLACE_ME", StringComparison.OrdinalIgnoreCase) || jwtSigningKey.Length < 32,
      "JWT signing key looks unsafe for production. Use a long random secret (>= 32 chars).");

    var forceHttps = bool.TryParse(app.Configuration["FORCE_HTTPS_REDIRECT"], out var f) && f;
    WarnIf("FORCE_HTTPS_REDIRECT", !forceHttps, "HTTPS redirect is not enabled in production mode.");

    var securityHeaders = bool.TryParse(app.Configuration["SECURITY_HEADERS_ENABLED"], out var she) ? she : true;
    WarnIf("SECURITY_HEADERS_ENABLED", !securityHeaders, "Security headers middleware is disabled in production mode.");

    var blockPrivate = bool.TryParse(app.Configuration["OUTBOUND_BLOCK_PRIVATE_NETWORK"], out var bpn) ? bpn : true;
    WarnIf("OUTBOUND_BLOCK_PRIVATE_NETWORK", !blockPrivate, "Outbound SSRF guard is disabled in production mode.");

    var storageProvider = (app.Configuration["STORAGE_PROVIDER"] ?? "local").Trim();
    WarnIf("STORAGE_PROVIDER", storageProvider.Equals("local", StringComparison.OrdinalIgnoreCase),
      "Storage provider is 'local' in production mode. Use object storage (e.g., Cloudflare R2 / S3-compatible) for uploads.");

    var seedAdminEnabled = string.Equals(app.Configuration["SEED_ADMIN_ENABLED"], "true", StringComparison.OrdinalIgnoreCase);
    WarnIf("SEED_ADMIN_ENABLED", seedAdminEnabled, "Admin seeding is enabled in production mode.");

    var devUnlimited = string.Equals(app.Configuration["SUBSCRIPTION_ENABLE_DEVELOPMENT_UNLIMITED_ACCESS"], "true", StringComparison.OrdinalIgnoreCase);
    WarnIf("SUBSCRIPTION_ENABLE_DEVELOPMENT_UNLIMITED_ACCESS", devUnlimited, "Development unlimited subscription override is enabled in production mode.");

    var stripeEnabled = string.Equals(app.Configuration["STRIPE_ENABLED"], "true", StringComparison.OrdinalIgnoreCase);
    var stripeWebhookSecret = app.Configuration["STRIPE_WEBHOOK_SECRET"] ?? string.Empty;
    WarnIf("STRIPE_WEBHOOK_SECRET", stripeEnabled && string.IsNullOrWhiteSpace(stripeWebhookSecret),
      "Stripe is enabled but STRIPE_WEBHOOK_SECRET is not set.");
  }
}

