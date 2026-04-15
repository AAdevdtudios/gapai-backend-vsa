namespace Core.Domain.Entities.Subscriptions;

// Used for Stripe webhook idempotency. Stripe retries webhooks and may deliver duplicates.
public sealed class StripeWebhookReceipt
{
  // Stripe event id, e.g. "evt_...".
  public string EventId { get; set; } = string.Empty;

  // Stripe event type, e.g. "checkout.session.completed".
  public string EventType { get; set; } = string.Empty;

  // processing|succeeded|failed
  public string Status { get; set; } = "processing";

  public DateTimeOffset ReceivedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset? ProcessedAtUtc { get; set; }

  // Optional last error (kept short; do not store sensitive data).
  public string Error { get; set; } = string.Empty;
}

