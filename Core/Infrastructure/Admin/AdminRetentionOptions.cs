namespace Core.Infrastructure.Admin;

public sealed class AdminRetentionOptions
{
  public int SystemErrorRetentionDays { get; set; } = 90;
  public int AuditRetentionDays { get; set; } = 180;
}
