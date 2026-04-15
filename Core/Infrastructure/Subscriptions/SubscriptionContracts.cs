namespace Core.Infrastructure.Subscriptions;

public sealed record SubscriptionUsageSummary(
  int QuestionsUsed,
  int QuestionLimit,
  int EssayGradingsUsed,
  int EssayGradingsLimit,
  int DocumentsUsed,
  int DocumentLimit,
  int ProcessedPagesUsed,
  int ProcessedPagesLimit);

public sealed record SubscriptionSummary(
  string PlanCode,
  string PlanName,
  int PriceUsdCents,
  int DiscountPercent,
  int EffectivePriceUsdCents,
  string Status,
  bool HasCompetitiveFeatures,
  bool HasDeepAnalytics,
  IReadOnlyList<string> AllowedChatTiers,
  bool IsUnlimitedForTesting,
  DateTimeOffset PeriodStartUtc,
  DateTimeOffset PeriodEndUtc,
  SubscriptionUsageSummary Usage);

public sealed record SubscriptionCheckResult(bool Allowed, string? Error = null);
