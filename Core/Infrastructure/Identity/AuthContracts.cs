using Core.Domain.Entities;

namespace Core.Infrastructure.Identity;

public enum AuthFailure
{
  None = 0,
  EmailTaken,
  DisplayNameTaken,
  InvalidCredentials,
  UserLocked,
  UserDeleted,
  InvalidRefreshToken,
  InvalidPasswordResetToken,
  UserNotFound,
  Forbidden,
  AccountAlreadyActive
}

public sealed record AuthTokens(
  string AccessToken,
  string RefreshToken,
  DateTimeOffset AccessTokenExpiresAtUtc,
  DateTimeOffset RefreshTokenExpiresAtUtc);

public sealed record AuthResult(
  bool Success,
  AuthFailure Failure,
  string Message,
  AppUser? User = null,
  AuthTokens? Tokens = null)
{
  public static AuthResult Ok(AppUser user, AuthTokens tokens, string message = "OK")
    => new(true, AuthFailure.None, message, user, tokens);

  public static AuthResult Fail(AuthFailure failure, string message)
    => new(false, failure, message);
}

public sealed record PasswordResetRequestResult(
  bool Success,
  string Message,
  string? ResetToken = null);

public sealed record PasswordResetConfirmResult(
  bool Success,
  AuthFailure Failure,
  string Message)
{
  public static PasswordResetConfirmResult Ok(string message = "Password has been reset.")
    => new(true, AuthFailure.None, message);

  public static PasswordResetConfirmResult Fail(AuthFailure failure, string message)
    => new(false, failure, message);
}
