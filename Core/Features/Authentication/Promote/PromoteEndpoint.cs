using Core.Infrastructure.Identity;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Promote;

public sealed class PromoteEndpoint(AuthService authService) : Endpoint<PromoteRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/promote");
    Tags("Authentication");
  }

  public override async Task HandleAsync(PromoteRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    if (!actor.IsAdmin)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await HttpContext.WriteErrorAsync("Admin role required.", ct: ct);
      return;
    }

    if (!_authService.TryPromoteToAdmin(req.UserId ?? Guid.Empty))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Target user not found.", ct: ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new { message = "User promoted to admin. User must login again." }, ct);
  }
}

public sealed class PromoteRequest
{
  public Guid? UserId { get; init; }
}

public sealed class PromoteRequestValidator : Validator<PromoteRequest>
{
  public PromoteRequestValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
  }
}
