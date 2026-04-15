namespace Core.Domain.Entities.Admin;

public sealed class SupportTicketNote
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid TicketId { get; set; }
  public required Guid AuthorUserId { get; set; }
  public required string Note { get; set; }
  public bool IsInternal { get; set; } = true;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
