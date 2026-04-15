namespace Core.Domain.Entities;

public sealed class PasswordResetToken
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public Guid UserId { get; set; }
  public string TokenHash { get; set; } = string.Empty;
  public DateTimeOffset ExpiresAtUtc { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset? UsedAtUtc { get; set; }
}
