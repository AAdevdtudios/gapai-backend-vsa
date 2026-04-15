using Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Core.Infrastructure.Analytics;

public sealed class ActivityLogService(AppDbContext db, AnalyticsOptions options, ILogger<ActivityLogService> logger)
{
  private readonly AppDbContext _db = db;
  private readonly AnalyticsOptions _options = options;
  private readonly ILogger<ActivityLogService> _logger = logger;
  public const int MaxActivitiesPerUser = 4;

  public async Task LogAsync(
    Guid ownerUserId,
    string activityType,
    string name,
    string data,
    Guid? projectId = null,
    Guid? libraryItemId = null,
    int quantity = 1,
    bool isStudyActivity = false,
    CancellationToken ct = default)
  {
    var entry = new ActivityLog
    {
      OwnerUserId = ownerUserId,
      ProjectId = projectId,
      LibraryItemId = libraryItemId,
      ActivityType = activityType,
      Name = name,
      Data = data,
      Quantity = Math.Max(1, quantity),
      IsStudyActivity = isStudyActivity,
      CreatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.ActivityLogs.AddAsync(entry, ct);
    await _db.SaveChangesAsync(ct);
  }

  public async Task DeleteExpiredActivitiesAsync(CancellationToken ct = default)
  {
    var retentionDays = Math.Max(7, _options.ActivityRetentionDays);
    var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);

    var deleted = await _db.ActivityLogs
      .Where(x => x.CreatedAtUtc < cutoff)
      .ExecuteDeleteAsync(ct);

    if (deleted > 0)
    {
      _logger.LogInformation("Deleted {count} expired activity logs older than {cutoff}.", deleted, cutoff);
    }
  }
}

public sealed class ActivityLogRetentionWorker(IServiceScopeFactory scopeFactory, ILogger<ActivityLogRetentionWorker> logger) : BackgroundService
{
  private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
  private readonly ILogger<ActivityLogRetentionWorker> _logger = logger;

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));

    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var activityLogService = scope.ServiceProvider.GetRequiredService<ActivityLogService>();
        await activityLogService.DeleteExpiredActivitiesAsync(stoppingToken);
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        break;
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed deleting expired activity logs.");
      }

      await timer.WaitForNextTickAsync(stoppingToken);
    }
  }
}
