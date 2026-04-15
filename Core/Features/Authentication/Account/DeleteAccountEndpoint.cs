using Core.Infrastructure.Identity;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Account;

public sealed class DeleteAccountEndpoint(AuthService authService) : EndpointWithoutRequest
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Delete("/auth/account");
    Tags("Authentication");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = _authService.SoftDeleteAccount(actor.UserId);
    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      message = "Account deleted. Use account recovery to restore access.",
      deletedAtUtc = result.User!.DeletedAtUtc
    }, ct);
  }
}
