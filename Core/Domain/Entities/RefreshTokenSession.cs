namespace Core.Domain.Entities;

public sealed class RefreshTokenSession
{
  public required string TokenHash { get; set; }
  public required Guid UserId { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public required DateTimeOffset ExpiresAtUtc { get; set; }
  public DateTimeOffset? RevokedAtUtc { get; set; }
  public string? ReplacedByTokenHash { get; set; }

  public bool IsActive(DateTimeOffset nowUtc) => RevokedAtUtc is null && ExpiresAtUtc > nowUtc;
}
