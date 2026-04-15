namespace Core.Domain.Entities.Subscriptions;

public sealed class SubscriptionPlan
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public string Code { get; set; } = string.Empty;
  public string Name { get; set; } = string.Empty;
  public int PriceUsdCents { get; set; }
  // Display-only plan bullets for landing page / dashboard. Not used for enforcement.
  // Stored as CSV in DB for admin-edit convenience; API exposes as array.
  public string MarketingFeaturesCsv { get; set; } = string.Empty;
  // Optional public CTA link (ex: marketing page or Stripe Payment Link). Not used for backend billing.
  public string MarketingCtaUrl { get; set; } = string.Empty;
  public int MonthlyQuestionLimit { get; set; }
  public int MonthlyEssayLimit { get; set; }
  public int DocumentLimit { get; set; }
  public int MonthlyProcessedPageLimit { get; set; }
  public bool HasCompetitiveFeatures { get; set; }
  public bool HasDeepAnalytics { get; set; }
  public string AllowedChatTiersJson { get; set; } = "[]";
  public int SortOrder { get; set; }
  public bool IsActive { get; set; } = true;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
