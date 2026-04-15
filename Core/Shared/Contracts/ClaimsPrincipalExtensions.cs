using System.Security.Claims;

namespace Core.Shared.Contracts;

public static class ClaimsPrincipalExtensions
{
  public static CurrentUser? ToCurrentUser(this ClaimsPrincipal principal)
  {
    var sub = principal.FindFirstValue(ClaimTypes.NameIdentifier);
    var email = principal.FindFirstValue(ClaimTypes.Email);
    var role = principal.FindFirstValue(ClaimTypes.Role);

    if (!Guid.TryParse(sub, out var userId) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(role))
    {
      return null;
    }

    return new CurrentUser(userId, email, role);
  }
}
