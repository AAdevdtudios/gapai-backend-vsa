namespace Core.Infrastructure.Analytics;

public sealed record RecentActivityItem(
  string Name,
  string Data,
  DateTimeOffset Time);

public sealed record AnalyticsSummaryResponse(
  int Streak,
  int TotalLibraryItems,
  int TotalProjects,
  int QuestionsAnswered,
  IReadOnlyList<RecentActivityItem> RecentActivities);

public sealed record ProjectAnalyticsResponse(
  Guid ProjectId,
  int Streak,
  int TotalLibraryItems,
  int NotesCount,
  int DocumentsCount,
  int LinksCount,
  int QuestionsAnswered,
  int ProgressLevel,
  IReadOnlyList<RecentActivityItem> RecentActivities);

public sealed record FeatureUsageItem(
  string Feature,
  string Action,
  int Events,
  int Quantity,
  int UniqueUsers);

public sealed record FeatureUsageMatrixResponse(
  string Range,
  DateTimeOffset FromUtc,
  int TotalEvents,
  int ActiveUsers,
  IReadOnlyList<FeatureUsageItem> Items);

public sealed record FeatureUsageByPlanItem(
  string PlanCode,
  string Feature,
  string Action,
  int Events,
  int Quantity,
  int UniqueUsers);

public sealed record FeatureUsageByPlanResponse(
  string Range,
  DateTimeOffset FromUtc,
  int TotalEvents,
  IReadOnlyList<FeatureUsageByPlanItem> Items);

public sealed record FeatureHealthItem(
  string Feature,
  int SuccessCount,
  int FailureCount,
  int StartedCount,
  int CompletedCount);

public sealed record FeatureHealthResponse(
  string Range,
  DateTimeOffset FromUtc,
  IReadOnlyList<FeatureHealthItem> Items);
