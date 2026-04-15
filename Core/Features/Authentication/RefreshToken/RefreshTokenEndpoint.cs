using Core.Infrastructure.Identity;
using FastEndpoints;

namespace Core.Features.Authentication.RefreshToken;

public sealed class RefreshTokenEndpoint(AuthService authService) : Endpoint<RefreshTokenRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/refresh");
    AllowAnonymous();
    Tags("Authentication");
  }

  public override async Task HandleAsync(RefreshTokenRequest req, CancellationToken ct)
  {
    var result = _authService.Refresh(req.RefreshToken!);

    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(AuthResponse.FromResult(result), ct);
  }
}

public sealed class RefreshTokenRequest
{
  public string? RefreshToken { get; init; }
}

public sealed class RefreshTokenValidator : Validator<RefreshTokenRequest>
{
  public RefreshTokenValidator()
  {
    RuleFor(x => x.RefreshToken).NotEmpty();
  }
}
