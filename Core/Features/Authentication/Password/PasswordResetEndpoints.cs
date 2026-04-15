using Core.Infrastructure.Identity;
using FastEndpoints;

namespace Core.Features.Authentication.Password;

public sealed class ForgotPasswordEndpoint(AuthService authService) : Endpoint<ForgotPasswordRequest, ForgotPasswordResponse>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/password/forgot");
    AllowAnonymous();
    Tags("Authentication");
  }

  public override async Task HandleAsync(ForgotPasswordRequest req, CancellationToken ct)
  {
    var result = _authService.RequestPasswordReset(req.Email!);
    await Send.OkAsync(new ForgotPasswordResponse
    {
      Message = result.Message,
      ResetToken = result.ResetToken
    }, ct);
  }
}

public sealed class ResetPasswordEndpoint(AuthService authService) : Endpoint<ResetPasswordRequest>
{
  private readonly AuthService _authService = authService;

  public override void Configure()
  {
    Post("/auth/password/reset");
    AllowAnonymous();
    Tags("Authentication");
  }

  public override async Task HandleAsync(ResetPasswordRequest req, CancellationToken ct)
  {
    var result = _authService.ResetPassword(req.Token!, req.NewPassword!);
    if (!result.Success)
    {
      await HttpContext.WriteAuthFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await Send.OkAsync(new { message = "Password has been reset." }, ct);
  }
}

public sealed class ForgotPasswordRequest
{
  public string? Email { get; init; }
}

public sealed class ForgotPasswordResponse
{
  public string Message { get; init; } = string.Empty;
  public string? ResetToken { get; init; }
}

public sealed class ResetPasswordRequest
{
  public string? Token { get; init; }
  public string? NewPassword { get; init; }
}

public sealed class ForgotPasswordValidator : Validator<ForgotPasswordRequest>
{
  public ForgotPasswordValidator()
  {
    RuleFor(x => x.Email)
      .Cascade(CascadeMode.Stop)
      .NotEmpty().WithMessage("Email is required.")
      .EmailAddress().WithMessage("Email is invalid.");
  }
}

public sealed class ResetPasswordValidator : Validator<ResetPasswordRequest>
{
  public ResetPasswordValidator()
  {
    RuleFor(x => x.Token)
      .Cascade(CascadeMode.Stop)
      .NotEmpty().WithMessage("Token is required.")
      .MinimumLength(20).WithMessage("Token is invalid.");

    RuleFor(x => x.NewPassword)
      .Cascade(CascadeMode.Stop)
      .NotEmpty().WithMessage("Password is required.")
      .MinimumLength(8).WithMessage("Password must be at least 8 characters.")
      .Matches("[A-Z]").WithMessage("Password needs an uppercase letter.")
      .Matches("[a-z]").WithMessage("Password needs a lowercase letter.")
      .Matches("[0-9]").WithMessage("Password needs a number.");
  }
}
