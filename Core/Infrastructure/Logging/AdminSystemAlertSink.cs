using Core.Infrastructure.Admin;

namespace Core.Infrastructure.Logging;

public sealed class AdminSystemAlertSink(IServiceScopeFactory scopeFactory, ILogger<AdminSystemAlertSink> logger) : ISystemAlertSink
{
  private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
  private readonly ILogger<AdminSystemAlertSink> _logger = logger;

  public async Task NotifyAsync(SystemAlert alert, CancellationToken ct = default)
  {
    try
    {
      using var scope = _scopeFactory.CreateScope();
      var adminService = scope.ServiceProvider.GetRequiredService<AdminService>();
      await adminService.LogSystemErrorAsync(
        alert.UserId,
        alert.Service,
        alert.Endpoint,
        alert.ErrorCode,
        alert.Message,
        alert.TraceId,
        metadata: new
        {
          alert.StatusCode,
          alert.RequestId,
          metadata = alert.Metadata
        },
        ct);
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "Failed sending system alert.");
    }
  }
}
