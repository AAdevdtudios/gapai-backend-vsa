using Core.Infrastructure.Identity;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Profile;

public sealed class UpdateNameEndpoint(AuthService authService) : Endpoint<UpdateNameRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Patch("/auth/profile/name");
    Tags("Authentication");
  }

  public override async Task HandleAsync(UpdateNameRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = _authService.UpdateName(actor.UserId, req.Name!);
    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      message = "Name updated.",
      user = new
      {
        result.User!.Id,
        result.User.Email,
        result.User.Name,
        result.User.DisplayName,
        result.User.Role,
        result.User.CreatedAtUtc
      }
    }, ct);
  }
}

public sealed class UpdateNameRequest
{
  public string? Name { get; init; }
}

public sealed class UpdateNameValidator : Validator<UpdateNameRequest>
{
  public UpdateNameValidator()
  {
    RuleFor(x => x.Name).NotEmpty().MinimumLength(2).MaximumLength(80);
  }
}
