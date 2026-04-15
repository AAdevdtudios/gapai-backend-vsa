namespace Core.Domain.Entities;

public sealed class SupportArticle
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Category { get; set; }
  public required string Question { get; set; }
  public required string Answer { get; set; }
  public int SortOrder { get; set; }
  public bool IsPublished { get; set; } = true;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
