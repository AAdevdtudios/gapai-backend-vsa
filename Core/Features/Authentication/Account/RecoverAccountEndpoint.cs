using Core.Features.Authentication;
using Core.Infrastructure.Identity;
using FastEndpoints;

namespace Core.Features.Authentication.Account;

public sealed class RecoverAccountEndpoint(AuthService authService) : Endpoint<RecoverAccountRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/account/recover");
    AllowAnonymous();
    Tags("Authentication");
  }

  public override async Task HandleAsync(RecoverAccountRequest req, CancellationToken ct)
  {
    var result = _authService.RecoverAccount(req.Email!, req.Password!);
    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(AuthResponse.FromResult(result), ct);
  }
}

public sealed class RecoverAccountRequest
{
  public string? Email { get; init; }
  public string? Password { get; init; }
}

public sealed class RecoverAccountValidator : Validator<RecoverAccountRequest>
{
  public RecoverAccountValidator()
  {
    RuleFor(x => x.Email).NotEmpty().EmailAddress();
    RuleFor(x => x.Password).NotEmpty();
  }
}
