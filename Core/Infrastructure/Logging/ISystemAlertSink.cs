namespace Core.Infrastructure.Logging;

public interface ISystemAlertSink
{
  Task NotifyAsync(SystemAlert alert, CancellationToken ct = default);
}
