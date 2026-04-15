using Core.Infrastructure.Identity;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Login;

public sealed class LoginEndpoint(AuthService authService) : Endpoint<LoginRequest, AuthResponse>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/login");
    AllowAnonymous();
    Tags("Authentication");
  }

  public override async Task HandleAsync(LoginRequest req, CancellationToken ct)
  {
    var result = _authService.Login(req.Email!, req.Password!);

    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    await Send.OkAsync(AuthResponse.FromResult(result), ct);
  }
}

public sealed class LoginRequest
{
  public string? Email { get; init; }
  public string? Password { get; init; }
}

public sealed class LoginValidator : Validator<LoginRequest>
{
  public LoginValidator()
  {
    RuleFor(x => x.Email)
      .Cascade(CascadeMode.Stop)
      .NotEmpty().WithMessage("Email is required.")
      .EmailAddress().WithMessage("Email is invalid.");
    RuleFor(x => x.Password)
      .NotEmpty().WithMessage("Password is required.");
  }
}
