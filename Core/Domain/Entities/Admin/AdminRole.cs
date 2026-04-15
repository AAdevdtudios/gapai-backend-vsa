namespace Core.Domain.Entities.Admin;

public sealed class AdminRole
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Name { get; set; }
  public string Description { get; set; } = string.Empty;
  public string FeatureKeysJson { get; set; } = "[]";
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
