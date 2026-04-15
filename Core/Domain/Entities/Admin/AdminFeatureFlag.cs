namespace Core.Domain.Entities.Admin;

public sealed class AdminFeatureFlag
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Key { get; set; }
  public bool Enabled { get; set; }
  public string Description { get; set; } = string.Empty;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
