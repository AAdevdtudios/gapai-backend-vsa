namespace Core.Infrastructure.Identity;

public sealed class PasswordResetOptions
{
  public const string SectionName = "PasswordReset";

  public int TokenMinutes { get; init; } = 30;
  public bool DebugReturnToken { get; init; }
  public bool DebugLogToken { get; init; }
  public string ResetDashboardUrl { get; init; } = string.Empty;
  public int ForgotPerEmailWindowMinutes { get; init; } = 15;
  public int ForgotPerEmailMax { get; init; } = 3;
}
