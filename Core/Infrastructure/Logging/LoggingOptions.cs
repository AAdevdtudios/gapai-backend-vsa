namespace Core.Infrastructure.Logging;

public sealed class LoggingOptions
{
  public bool LogClientErrors { get; set; } = false;
  public int[] ClientErrorStatusCodes { get; set; } = [401, 403, 413, 429];
}
