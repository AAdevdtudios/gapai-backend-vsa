namespace Core.Domain.Entities;

public sealed class FeedbackVote
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid FeedbackItemId { get; set; }
  public required Guid UserId { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
