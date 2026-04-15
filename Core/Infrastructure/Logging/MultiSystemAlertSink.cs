namespace Core.Infrastructure.Logging;

public sealed class MultiSystemAlertSink(AdminSystemAlertSink adminSink, SystemAlertHub alertHub) : ISystemAlertSink
{
  private readonly AdminSystemAlertSink _adminSink = adminSink;
  private readonly SystemAlertHub _alertHub = alertHub;

  public async Task NotifyAsync(SystemAlert alert, CancellationToken ct = default)
  {
    await _adminSink.NotifyAsync(alert, ct);
    _alertHub.Publish(alert);
  }
}
