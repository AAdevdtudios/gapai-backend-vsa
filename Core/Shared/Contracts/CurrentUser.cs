namespace Core.Shared.Contracts;

public sealed record CurrentUser(Guid UserId, string Email, string Role)
{
  public bool IsAdmin
    => string.Equals(Role, "admin", StringComparison.OrdinalIgnoreCase)
       || string.Equals(Role, "superadmin", StringComparison.OrdinalIgnoreCase);
}
