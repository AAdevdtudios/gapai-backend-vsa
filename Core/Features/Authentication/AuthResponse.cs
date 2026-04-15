using Core.Infrastructure.Identity;

namespace Core.Features.Authentication;

public sealed class AuthResponse
{
  public required Guid UserId { get; init; }
  public required string Email { get; init; }
  public required string Name { get; init; }
  public required string DisplayName { get; init; }
  public required string Role { get; init; }
  public required string AccessToken { get; init; }
  public required DateTimeOffset AccessTokenExpiresAtUtc { get; init; }
  public required string RefreshToken { get; init; }
  public required DateTimeOffset RefreshTokenExpiresAtUtc { get; init; }

  public static AuthResponse FromResult(AuthResult result)
  {
    return new AuthResponse
    {
      UserId = result.User!.Id,
      Email = result.User.Email,
      Name = result.User.Name,
      DisplayName = result.User.DisplayName,
      Role = result.User.Role,
      AccessToken = result.Tokens!.AccessToken,
      AccessTokenExpiresAtUtc = result.Tokens.AccessTokenExpiresAtUtc,
      RefreshToken = result.Tokens.RefreshToken,
      RefreshTokenExpiresAtUtc = result.Tokens.RefreshTokenExpiresAtUtc
    };
  }
}
