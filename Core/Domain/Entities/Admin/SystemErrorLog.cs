namespace Core.Domain.Entities.Admin;

public sealed class SystemErrorLog
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid? UserId { get; set; }
  public required string Service { get; set; }
  public required string Endpoint { get; set; }
  public required string ErrorCode { get; set; }
  public required string Message { get; set; }
  public string Tag { get; set; } = "system";
  public string Location { get; set; } = "api";
  public string TraceId { get; set; } = string.Empty;
  public int Count { get; set; } = 1;
  public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;
  public string MetadataJson { get; set; } = string.Empty;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
