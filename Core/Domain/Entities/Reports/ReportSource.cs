namespace Core.Domain.Entities.Reports;

public sealed class ReportSource
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid ReportId { get; set; }
  public Guid OwnerUserId { get; set; }

  // library|url|web
  public string SourceType { get; set; } = ReportSourceTypes.Web;
  public Guid? LibraryItemId { get; set; }

  public string Title { get; set; } = string.Empty;
  public string Url { get; set; } = string.Empty;

  // Extracted/normalized text used for grounding (truncated to keep DB reasonable).
  public string ExtractedText { get; set; } = string.Empty;

  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public static class ReportSourceTypes
{
  public const string Library = "library";
  public const string Url = "url";
  public const string Web = "web";
}

