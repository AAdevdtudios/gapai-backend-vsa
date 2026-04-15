namespace Core.Domain.Entities.Adaptive;

public sealed class LibraryInsightSegment
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid LibraryItemId { get; set; }
  public required Guid OwnerUserId { get; set; }
  public int SegmentIndex { get; set; }
  public string Heading { get; set; } = string.Empty;
  public string Summary { get; set; } = string.Empty;
  public string KeywordsJson { get; set; } = "[]";
  public double DifficultyScore { get; set; }
  public double QuestionabilityScore { get; set; }
  public int CharStart { get; set; }
  public int CharEnd { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
