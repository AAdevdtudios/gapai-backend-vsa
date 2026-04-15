namespace Core.Infrastructure.Subscriptions;

public sealed class StripeOptions
{
  public const string SectionName = "Stripe";

  public bool Enabled { get; set; }
  public string SecretKey { get; set; } = string.Empty;
  public string WebhookSecret { get; set; } = string.Empty;

  // Where Stripe redirects the browser after checkout/portal.
  // These should be absolute URLs.
  public string SuccessUrl { get; set; } = string.Empty;
  public string CancelUrl { get; set; } = string.Empty;
  public string PortalReturnUrl { get; set; } = string.Empty;

  // Stripe Price IDs (recurring) for subscription plans.
  public string BasicPriceId { get; set; } = string.Empty;
  public string ProPriceId { get; set; } = string.Empty;

  // Webhook signature tolerance. Stripe recommends a small tolerance window.
  public int WebhookToleranceSeconds { get; set; } = 300;
}

