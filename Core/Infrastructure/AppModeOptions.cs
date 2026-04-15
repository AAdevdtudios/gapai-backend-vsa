namespace Core.Infrastructure;

public sealed class AppModeOptions
{
  // dev|prod (separate from ASPNETCORE_ENVIRONMENT, used for feature defaults).
  public string Mode { get; set; } = "dev";

  public bool IsProd => Mode.Equals("prod", StringComparison.OrdinalIgnoreCase)
    || Mode.Equals("production", StringComparison.OrdinalIgnoreCase);
}

