using Core.Infrastructure.Identity;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Logout;

public sealed class LogoutEndpoint(AuthService authService) : Endpoint<LogoutRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/logout");
    Tags("Authentication");
  }

  public override async Task HandleAsync(LogoutRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = _authService.Logout(req.RefreshToken!);
    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new { message = "Logged out." }, ct);
  }
}

public sealed class LogoutRequest
{
  public string? RefreshToken { get; init; }
}

public sealed class LogoutValidator : Validator<LogoutRequest>
{
  public LogoutValidator()
  {
    RuleFor(x => x.RefreshToken).NotEmpty();
  }
}
