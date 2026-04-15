using Core.Infrastructure.Identity;
using Core.Shared.Contracts;

namespace Core.Features.Authentication;

public static class AuthHttpExtensions
{
  public static Task WriteAuthFailureAsync(this HttpContext context, AuthResult result, CancellationToken ct)
    => context.WriteAuthFailureAsync(result.Failure, result.Message, ct);

  public static Task WriteAuthFailureAsync(this HttpContext context, AuthFailure failure, string message, CancellationToken ct)
  {
    context.Response.StatusCode = failure switch
    {
      AuthFailure.EmailTaken => StatusCodes.Status409Conflict,
      AuthFailure.DisplayNameTaken => StatusCodes.Status409Conflict,
      AuthFailure.InvalidCredentials => StatusCodes.Status401Unauthorized,
      AuthFailure.UserLocked => StatusCodes.Status423Locked,
      AuthFailure.UserDeleted => StatusCodes.Status403Forbidden,
      AuthFailure.InvalidRefreshToken => StatusCodes.Status401Unauthorized,
      AuthFailure.InvalidPasswordResetToken => StatusCodes.Status400BadRequest,
      AuthFailure.UserNotFound => StatusCodes.Status404NotFound,
      AuthFailure.AccountAlreadyActive => StatusCodes.Status409Conflict,
      AuthFailure.Forbidden => StatusCodes.Status403Forbidden,
      _ => StatusCodes.Status400BadRequest
    };

    var errors = failure switch
    {
      AuthFailure.EmailTaken => new Dictionary<string, string[]>
      {
        ["email"] = [message]
      },
      AuthFailure.DisplayNameTaken => new Dictionary<string, string[]>
      {
        ["displayName"] = [message]
      },
      _ => null
    };

    var (errorMessage, code) = failure switch
    {
      AuthFailure.EmailTaken => ("Validation failed.", "Conflict"),
      AuthFailure.DisplayNameTaken => ("Validation failed.", "Conflict"),
      _ => (message, ApiErrorResponseFactory.MapCode(context.Response.StatusCode))
    };

    return context.WriteErrorAsync(errorMessage, code, errors, ct);
  }
}
