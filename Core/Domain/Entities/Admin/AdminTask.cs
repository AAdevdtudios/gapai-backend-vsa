namespace Core.Domain.Entities.Admin;

public sealed class AdminTask
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Route { get; set; }
  public required string Title { get; set; }
  public string Description { get; set; } = string.Empty;
  public string Status { get; set; } = "open";
  public DateTimeOffset? DueAtUtc { get; set; }
  public Guid CreatedByUserId { get; set; }
  public Guid? UpdatedByUserId { get; set; }
  public DateTimeOffset? LastOpenedAtUtc { get; set; }
  public int OpenCount { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
