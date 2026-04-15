namespace Core.Domain.Entities.Subscriptions;

public enum SubscriptionStatus
{
  Trialing = 0,
  Active = 1,
  PastDue = 2,
  Canceled = 3,
  Expired = 4
}

public sealed class UserSubscription
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid UserId { get; set; }
  public string PlanCode { get; set; } = "free";
  public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;
  public int DiscountPercent { get; set; }
  public string Provider { get; set; } = "internal";
  public string ProviderCustomerId { get; set; } = string.Empty;
  public string ProviderSubscriptionId { get; set; } = string.Empty;
  public DateTimeOffset CurrentPeriodStartUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset CurrentPeriodEndUtc { get; set; } = DateTimeOffset.UtcNow.AddMonths(1);
  public bool IsTestingOverride { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
