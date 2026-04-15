namespace Core.Domain.Entities.Admin;

public sealed class AdminNotificationRouting
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public string DefaultEmail { get; set; } = string.Empty;
  public string EscalationEmail { get; set; } = string.Empty;
  public string WebhookUrl { get; set; } = string.Empty;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
