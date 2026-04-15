namespace Core.Domain.Entities.Reports;

public sealed class ReportDocument
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid OwnerUserId { get; set; }
  public Guid ProjectId { get; set; }

  public string Title { get; set; } = string.Empty;
  public string Prompt { get; set; } = string.Empty;
  public string Status { get; set; } = ReportStatuses.Draft;

  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public static class ReportStatuses
{
  public const string Draft = "draft";
  public const string Ready = "ready";
  public const string Failed = "failed";
}

