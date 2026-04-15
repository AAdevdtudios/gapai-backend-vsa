namespace Core.Domain.Entities;

public sealed class AppUser
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Email { get; set; }
  public required string Name { get; set; }
  public required string DisplayName { get; set; }
  public required string PasswordHash { get; set; }
  public string Role { get; set; } = "user";
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public bool IsLocked { get; set; }
  public bool IsSuspended { get; set; }
  public int FailedLoginAttempts { get; set; }
  public bool IsDeleted { get; set; }
  public DateTimeOffset? DeletedAtUtc { get; set; }
}
