namespace Core.Domain.Entities;

public sealed class FeedbackItem
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public required string Category { get; set; }
  public required string Title { get; set; }
  public required string Description { get; set; }
  // Optional structured metadata for non-feedback use cases (e.g., roadmap/coming-soon cards).
  public string MetadataJson { get; set; } = string.Empty;
  public int OverallExperienceRating { get; set; }
  public string Status { get; set; } = "open";
  public string AdminResolution { get; set; } = string.Empty;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
