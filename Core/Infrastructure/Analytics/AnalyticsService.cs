using Core.Shared.Contracts;
using Core.Domain.Entities.Adaptive;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Analytics;

public sealed class AnalyticsService(AppDbContext db)
{
  private readonly AppDbContext _db = db;
  private sealed record ActivityUsageProjection(Guid OwnerUserId, string ActivityType, string Name, int Quantity);
  private sealed record FeatureUsageProjection(Guid OwnerUserId, string Feature, string Action, int Quantity);

  public async Task<AnalyticsSummaryResponse> GetSummaryAsync(CurrentUser actor, CancellationToken ct = default)
  {
    var totalLibraryItems = await _db.LibraryItems
      .AsNoTracking()
      .CountAsync(x => x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    var totalProjects = await _db.ProjectItems
      .AsNoTracking()
      .CountAsync(x => x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    var questionsAnswered = await _db.AdaptiveProgressSignals
      .AsNoTracking()
      .CountAsync(x => x.OwnerUserId == actor.UserId && x.Source == AdaptiveSignalSource.AnswerVerification, ct);

    var recentActivities = await _db.ActivityLogs
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Take(ActivityLogService.MaxActivitiesPerUser)
      .Select(x => new RecentActivityItem(x.Name, x.Data, x.CreatedAtUtc))
      .ToListAsync(ct);

    var streak = await CalculateStreakAsync(actor.UserId, null, ct);

    return new AnalyticsSummaryResponse(
      streak,
      totalLibraryItems,
      totalProjects,
      questionsAnswered,
      recentActivities);
  }

  public async Task<(bool Success, string Message, ProjectAnalyticsResponse? Data)> GetProjectSummaryAsync(CurrentUser actor, Guid projectId, CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var libraries = await _db.LibraryItems
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId && x.ProjectId == projectId && !x.IsDeleted)
      .Select(x => x.LibraryItemType)
      .ToListAsync(ct);

    var questionsAnswered = await _db.AdaptiveProgressSignals
      .AsNoTracking()
      .CountAsync(x => x.OwnerUserId == actor.UserId && x.ProjectId == projectId && x.Source == AdaptiveSignalSource.AnswerVerification, ct);

    var progressLevel = await _db.AdaptiveProgressSnapshots
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId && x.ProjectId == projectId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Select(x => (int?)Math.Round(x.ProgressScore, MidpointRounding.AwayFromZero))
      .FirstOrDefaultAsync(ct) ?? 0;

    var recentActivities = await _db.ActivityLogs
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId && x.ProjectId == projectId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Take(ActivityLogService.MaxActivitiesPerUser)
      .Select(x => new RecentActivityItem(x.Name, x.Data, x.CreatedAtUtc))
      .ToListAsync(ct);

    var streak = await CalculateStreakAsync(actor.UserId, projectId, ct);

    var notesCount = libraries.Count(x => x == Domain.Entities.LibraryItemType.Note);
    var docsCount = libraries.Count(x => x == Domain.Entities.LibraryItemType.Docs);
    var linksCount = libraries.Count(x => x == Domain.Entities.LibraryItemType.Url);

    return (true, "OK", new ProjectAnalyticsResponse(
      projectId,
      streak,
      libraries.Count,
      notesCount,
      docsCount,
      linksCount,
      questionsAnswered,
      progressLevel,
      recentActivities));
  }

  private async Task<int> CalculateStreakAsync(Guid ownerUserId, Guid? projectId, CancellationToken ct)
  {
    var query = _db.AdaptiveProgressSignals
      .AsNoTracking()
      .Where(x => x.OwnerUserId == ownerUserId && x.Source == AdaptiveSignalSource.AnswerVerification);

    if (projectId.HasValue)
    {
      query = query.Where(x => x.ProjectId == projectId.Value);
    }

    var activityTimes = await query
      .Select(x => x.CreatedAtUtc)
      .ToListAsync(ct);

    var dates = activityTimes
      .Select(x => x.UtcDateTime.Date)
      .Distinct()
      .OrderByDescending(x => x)
      .ToList();

    if (dates.Count == 0)
    {
      return 0;
    }

    var today = DateTime.UtcNow.Date;
    var current = dates[0];
    if (current != today && current != today.AddDays(-1))
    {
      return 0;
    }

    var streak = 1;
    for (var i = 1; i < dates.Count; i++)
    {
      if (dates[i] == current.AddDays(-1))
      {
        streak++;
        current = dates[i];
        continue;
      }

      break;
    }

    return streak;
  }

  public async Task<FeatureUsageMatrixResponse> GetFeatureUsageMatrixAsync(string? range, CancellationToken ct = default)
  {
    var normalizedRange = NormalizeRange(range);
    var from = RangeToFrom(normalizedRange);

    var activityRows = await GetActivityUsageRowsAsync(from, ct);

    var activeUsers = activityRows
      .Select(x => x.OwnerUserId)
      .Distinct()
      .Count();

    var items = activityRows
      .GroupBy(x => new { x.Feature, x.Action })
      .Select(group => new FeatureUsageItem(
        group.Key.Feature,
        group.Key.Action,
        group.Count(),
        group.Sum(x => x.Quantity),
        group.Select(x => x.OwnerUserId).Distinct().Count()))
      .OrderByDescending(x => x.Events)
      .ThenBy(x => x.Feature)
      .ThenBy(x => x.Action)
      .ToList();

    return new FeatureUsageMatrixResponse(
      normalizedRange,
      from,
      activityRows.Count,
      activeUsers,
      items);
  }

  public async Task<FeatureUsageByPlanResponse> GetFeatureUsageByPlanAsync(string? range, CancellationToken ct = default)
  {
    var normalizedRange = NormalizeRange(range);
    var from = RangeToFrom(normalizedRange);
    var activityRows = await GetActivityUsageRowsAsync(from, ct);

    var planByUser = await _db.UserSubscriptions
      .AsNoTracking()
      .GroupBy(x => x.UserId)
      .Select(group => group
        .OrderByDescending(x => x.UpdatedAtUtc)
        .Select(x => new { x.UserId, x.PlanCode })
        .First())
      .ToDictionaryAsync(x => x.UserId, x => x.PlanCode, ct);

    var items = activityRows
      .GroupBy(x => new
      {
        PlanCode = ResolvePlanCode(planByUser, x.OwnerUserId),
        x.Feature,
        x.Action
      })
      .Select(group => new FeatureUsageByPlanItem(
        group.Key.PlanCode,
        group.Key.Feature,
        group.Key.Action,
        group.Count(),
        group.Sum(x => x.Quantity),
        group.Select(x => x.OwnerUserId).Distinct().Count()))
      .OrderBy(x => x.PlanCode)
      .ThenByDescending(x => x.Events)
      .ThenBy(x => x.Feature)
      .ThenBy(x => x.Action)
      .ToList();

    return new FeatureUsageByPlanResponse(
      normalizedRange,
      from,
      activityRows.Count,
      items);
  }

  public async Task<FeatureHealthResponse> GetFeatureHealthAsync(string? range, CancellationToken ct = default)
  {
    var normalizedRange = NormalizeRange(range);
    var from = RangeToFrom(normalizedRange);

    var rows = await _db.ActivityLogs
      .AsNoTracking()
      .Where(x => x.CreatedAtUtc >= from)
      .Select(x => new { x.ActivityType })
      .ToListAsync(ct);

    var items = new List<FeatureHealthItem>
    {
      BuildHealthItem(
        "reports",
        successCount: rows.Count(x => x.ActivityType == "report-created" || x.ActivityType == "report-updated"),
        failureCount: rows.Count(x => x.ActivityType == "report-failed"),
        startedCount: rows.Count(x => x.ActivityType == "report-created" || x.ActivityType == "report-updated" || x.ActivityType == "report-failed"),
        completedCount: rows.Count(x => x.ActivityType == "report-created" || x.ActivityType == "report-updated")),
      BuildHealthItem(
        "adaptive-questions",
        successCount: rows.Count(x => x.ActivityType == "question-generated" || x.ActivityType == "questions-solved"),
        failureCount: 0,
        startedCount: rows.Count(x => x.ActivityType == "question-requested"),
        completedCount: rows.Count(x => x.ActivityType == "question-generated" || x.ActivityType == "questions-solved")),
      BuildHealthItem(
        "ai-chat",
        successCount: rows.Count(x => x.ActivityType == "adaptive-chat"),
        failureCount: 0,
        startedCount: rows.Count(x => x.ActivityType == "adaptive-chat"),
        completedCount: rows.Count(x => x.ActivityType == "adaptive-chat")),
      BuildHealthItem(
        "uploads",
        successCount: rows.Count(x => x.ActivityType == "upload"),
        failureCount: 0,
        startedCount: rows.Count(x => x.ActivityType == "upload" || x.ActivityType == "upload-deleted"),
        completedCount: rows.Count(x => x.ActivityType == "upload" || x.ActivityType == "upload-deleted")),
      BuildHealthItem(
        "subscriptions",
        successCount: rows.Count(x => x.ActivityType == "billing-portal-opened"),
        failureCount: 0,
        startedCount: rows.Count(x => x.ActivityType == "billing-checkout-started"),
        completedCount: rows.Count(x => x.ActivityType == "billing-portal-opened"))
    };

    return new FeatureHealthResponse(normalizedRange, from, items);
  }

  private static string NormalizeRange(string? range)
    => range?.Trim().ToLowerInvariant() switch
    {
      "24h" => "24h",
      "7d" => "7d",
      "90d" => "90d",
      _ => "30d"
    };

  private static DateTimeOffset RangeToFrom(string range)
    => range switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

  private async Task<List<FeatureUsageProjection>> GetActivityUsageRowsAsync(DateTimeOffset from, CancellationToken ct)
  {
    var sourceRows = await _db.ActivityLogs
      .AsNoTracking()
      .Where(x => x.CreatedAtUtc >= from)
      .Select(x => new ActivityUsageProjection(x.OwnerUserId, x.ActivityType, x.Name, x.Quantity))
      .ToListAsync(ct);

    return sourceRows
      .Select(MapFeatureUsage)
      .OfType<(Guid OwnerUserId, string Feature, string Action, int Quantity)>()
      .Select(x => new FeatureUsageProjection(x.OwnerUserId, x.Feature, x.Action, x.Quantity))
      .ToList();
  }

  private static string ResolvePlanCode(IReadOnlyDictionary<Guid, string> planByUser, Guid ownerUserId)
    => planByUser.TryGetValue(ownerUserId, out var planCode) && !string.IsNullOrWhiteSpace(planCode)
      ? planCode
      : "free";

  private static FeatureHealthItem BuildHealthItem(string feature, int successCount, int failureCount, int startedCount, int completedCount)
    => new(feature, successCount, failureCount, startedCount, completedCount);

  private static (Guid OwnerUserId, string Feature, string Action, int Quantity)? MapFeatureUsage(ActivityUsageProjection item)
  {
    return item.ActivityType switch
    {
      "upload" => (item.OwnerUserId, "uploads", "created", item.Quantity),
      "upload-deleted" => (item.OwnerUserId, "uploads", "deleted", item.Quantity),
      "project-created" => (item.OwnerUserId, "projects", "created", item.Quantity),
      "project-updated" => (item.OwnerUserId, "projects", "updated", item.Quantity),
      "project-deleted" => (item.OwnerUserId, "projects", "deleted", item.Quantity),
      "project-library-detached" => (item.OwnerUserId, "projects", "library-detached", item.Quantity),
      "question-requested" => (item.OwnerUserId, "adaptive-questions", "requested", item.Quantity),
      "question-generated" => (item.OwnerUserId, "adaptive-questions", "generated", item.Quantity),
      "questions-solved" => (item.OwnerUserId, "adaptive-questions", "evaluated", item.Quantity),
      "adaptive-chat" => (item.OwnerUserId, "ai-chat", "message-sent", item.Quantity),
      "report-created" => (item.OwnerUserId, "reports", "created", item.Quantity),
      "report-updated" => (item.OwnerUserId, "reports", "updated", item.Quantity),
      "report-failed" => (item.OwnerUserId, "reports", "failed", item.Quantity),
      "billing-checkout-started" => (item.OwnerUserId, "subscriptions", "checkout-started", item.Quantity),
      "billing-portal-opened" => (item.OwnerUserId, "subscriptions", "portal-opened", item.Quantity),
      "library-created" => (item.OwnerUserId, InferLibraryFeature(item.Name), "created", item.Quantity),
      "library-updated" => (item.OwnerUserId, InferLibraryFeature(item.Name), "updated", item.Quantity),
      "library-deleted" => (item.OwnerUserId, InferLibraryFeature(item.Name), "deleted", item.Quantity),
      _ => null
    };
  }

  private static string InferLibraryFeature(string name)
  {
    var normalized = (name ?? string.Empty).Trim().ToLowerInvariant();
    if (normalized.Contains("note", StringComparison.Ordinal))
    {
      return "notes";
    }

    if (normalized.Contains("document", StringComparison.Ordinal) || normalized.Contains("docs", StringComparison.Ordinal))
    {
      return "documents";
    }

    if (normalized.Contains("link", StringComparison.Ordinal) || normalized.Contains("url", StringComparison.Ordinal))
    {
      return "links";
    }

    return "library";
  }
}
