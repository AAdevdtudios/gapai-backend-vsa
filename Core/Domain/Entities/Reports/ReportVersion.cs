namespace Core.Domain.Entities.Reports;

public sealed class ReportVersion
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid ReportId { get; set; }
  public Guid OwnerUserId { get; set; }

  public int Version { get; set; }
  public string ContentMarkdown { get; set; } = string.Empty;

  // Optional structured extras for the frontend.
  public string ChartsJson { get; set; } = "[]";
  public string ValidationJson { get; set; } = "{}";

  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

