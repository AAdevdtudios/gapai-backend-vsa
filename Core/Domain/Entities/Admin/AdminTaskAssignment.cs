namespace Core.Domain.Entities.Admin;

public sealed class AdminTaskAssignment
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid TaskId { get; set; }
  public Guid UserId { get; set; }
  public DateTimeOffset AssignedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
