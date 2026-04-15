namespace Core.Domain.Entities.Admin;

public sealed class AdminAuditLog
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid ActorUserId { get; set; }
  public required string ActorEmail { get; set; }
  public required string ActorDisplayName { get; set; }
  public required string Action { get; set; }
  public required string TargetType { get; set; }
  public string TargetId { get; set; } = string.Empty;
  public string BeforeSummary { get; set; } = string.Empty;
  public string AfterSummary { get; set; } = string.Empty;
  public string RequestId { get; set; } = string.Empty;
  public string IpAddress { get; set; } = string.Empty;
  public string UserAgent { get; set; } = string.Empty;
  public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
}
