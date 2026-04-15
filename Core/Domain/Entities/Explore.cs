namespace Core.Domain.Entities;

public sealed class Explore
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Title { get; set; }
  public required string Description { get; set; }
  public int Downloads { get; set; } = 0;
  public required string Copyright { get; set; }
  public required string Url { get; set; }
  public required Guid CategoryId { get; set; }
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset CreatedAtUtc { get; set; }
}
