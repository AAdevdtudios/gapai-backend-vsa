using Core.Infrastructure.Identity;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Profile;

public sealed class UpdateDisplayNameEndpoint(AuthService authService) : Endpoint<UpdateDisplayNameRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Patch("/auth/profile/username");
    Tags("Authentication");
  }

  public override async Task HandleAsync(UpdateDisplayNameRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = _authService.UpdateDisplayName(actor.UserId, req.DisplayName!);
    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      message = "Username updated.",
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

public sealed class UpdateDisplayNameRequest
{
  public string? DisplayName { get; init; }
}

public sealed class UpdateDisplayNameValidator : Validator<UpdateDisplayNameRequest>
{
  public UpdateDisplayNameValidator()
  {
    RuleFor(x => x.DisplayName)
      .NotEmpty()
      .MinimumLength(3)
      .MaximumLength(40)
      .Matches("^[a-zA-Z0-9._-]+$")
      .WithMessage("Username can only contain letters, numbers, dot, underscore, or hyphen.");
  }
}
