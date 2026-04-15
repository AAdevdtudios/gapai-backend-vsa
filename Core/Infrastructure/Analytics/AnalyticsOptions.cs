namespace Core.Infrastructure.Analytics;

public sealed class AnalyticsOptions
{
  public const string SectionName = "Analytics";

  public int ActivityRetentionDays { get; init; } = 180;
}
