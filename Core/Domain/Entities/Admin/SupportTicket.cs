namespace Core.Domain.Entities.Admin;

public sealed class SupportTicket
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public Guid? AssigneeUserId { get; set; }
  public required string Title { get; set; }
  public required string Description { get; set; }
  public string Module { get; set; } = "General";
  public string Priority { get; set; } = "medium";
  public string Status { get; set; } = "open";
  public DateTimeOffset? SlaTargetUtc { get; set; }
  public bool SlaBreached { get; set; }
  public string ResolutionReason { get; set; } = string.Empty;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
