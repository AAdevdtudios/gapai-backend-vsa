namespace Core.Infrastructure.Subscriptions;

public sealed class SubscriptionOptions
{
  public const string SectionName = "Subscription";

  public bool EnableDevelopmentUnlimitedAccess { get; set; } = false;
  public string[] UnlimitedAccessEmails { get; set; } = [];
}
