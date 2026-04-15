namespace Core.Domain.Entities;

public sealed class ActivityLog
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public Guid? ProjectId { get; set; }
  public Guid? LibraryItemId { get; set; }
  public required string ActivityType { get; set; }
  public required string Name { get; set; }
  public string Data { get; set; } = string.Empty;
  public int Quantity { get; set; } = 1;
  public bool IsStudyActivity { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
