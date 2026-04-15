using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Core.Infrastructure.Admin;

public sealed class AdminRetentionWorker(IServiceScopeFactory scopeFactory, IOptions<AdminRetentionOptions> options, ILogger<AdminRetentionWorker> logger) : BackgroundService
{
  private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
  private readonly AdminRetentionOptions _options = options.Value;
  private readonly ILogger<AdminRetentionWorker> _logger = logger;

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var now = DateTimeOffset.UtcNow;
        var errorCutoff = now.AddDays(-Math.Max(7, _options.SystemErrorRetentionDays));
        var auditCutoff = now.AddDays(-Math.Max(30, _options.AuditRetentionDays));

        await db.SystemErrorLogs
          .Where(x => x.LastSeenUtc < errorCutoff)
          .ExecuteDeleteAsync(stoppingToken);

        await db.AdminAuditLogs
          .Where(x => x.TimestampUtc < auditCutoff)
          .ExecuteDeleteAsync(stoppingToken);
      }
      catch (OperationCanceledException)
      {
        return;
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Admin retention worker failed.");
      }

      try
      {
        await Task.Delay(TimeSpan.FromHours(12), stoppingToken);
      }
      catch (OperationCanceledException)
      {
        return;
      }
    }
  }
}
