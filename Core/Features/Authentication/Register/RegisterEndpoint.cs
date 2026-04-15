using Core.Infrastructure.Identity;
using FastEndpoints;

namespace Core.Features.Authentication.Register;

public sealed class RegisterEndpoint(AuthService authService) : Endpoint<RegisterRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/register");
    AllowAnonymous();
    Tags("Authentication");
  }

  public override async Task HandleAsync(RegisterRequest req, CancellationToken ct)
  {
    var name = string.IsNullOrWhiteSpace(req.Name) ? req.DisplayName : req.Name;
    var displayName = req.DisplayName;
    var result = _authService.Register(req.Email!, name!, displayName!, req.Password!);

    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(AuthResponse.FromResult(result), ct);
  }
}

public sealed class RegisterRequest
{
  public string? Email { get; init; }
  public string? Name { get; init; }
  public string? DisplayName { get; init; }
  public string? Password { get; init; }
}

public sealed class RegisterValidator : Validator<RegisterRequest>
{
  public RegisterValidator()
  {
    RuleFor(x => x.Email)
      .Cascade(CascadeMode.Stop)
      .NotEmpty().WithMessage("Email is required.")
      .EmailAddress().WithMessage("Email is invalid.");
    When(x => !string.IsNullOrWhiteSpace(x.Name), () =>
    {
      RuleFor(x => x.Name!)
        .MinimumLength(2)
        .WithMessage("Name must be at least 2 characters.")
        .MaximumLength(80)
        .WithMessage("Name must be 80 characters or fewer.");
    });
    RuleFor(x => x.DisplayName)
      .Cascade(CascadeMode.Stop)
      .NotEmpty()
      .WithMessage("Username is required.")
      .MinimumLength(3)
      .WithMessage("Username must be at least 3 characters.")
      .MaximumLength(40)
      .WithMessage("Username must be 40 characters or fewer.")
      .Matches("^[a-zA-Z0-9._-]+$")
      .WithMessage("Username can only contain letters, numbers, dot, underscore, or hyphen.");
    RuleFor(x => x.Password)
      .Cascade(CascadeMode.Stop)
      .NotEmpty().WithMessage("Password is required.")
      .MinimumLength(8).WithMessage("Password must be at least 8 characters.")
      .Matches("[A-Z]").WithMessage("Password needs an uppercase letter.")
      .Matches("[a-z]").WithMessage("Password needs a lowercase letter.")
      .Matches("[0-9]").WithMessage("Password needs a number.");
  }
}
