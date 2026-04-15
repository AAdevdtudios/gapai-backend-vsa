namespace Core.Infrastructure.Reports;

public sealed class ReportOptions
{
  public const string SectionName = "Reports";

  public string DefaultTier { get; set; } = "local-basic";

  public int MaxWebSources { get; set; } = 8;
  public int MaxUserUrls { get; set; } = 2;
  public int MaxExtractCharsPerSource { get; set; } = 20_000;
  public int MaxCombinedSourceChars { get; set; } = 200_000;
  public int MaxReportMarkdownChars { get; set; } = 35_000;
  public int MinSourcesRequired { get; set; } = 3;
  public int MinDistinctCitationsRequired { get; set; } = 3;
  public int MinReportMarkdownChars { get; set; } = 4_500;
  public int GenerationMaxAttempts { get; set; } = 3;

  // Comma-separated domains to prioritize when selecting web sources (optional).
  public string PreferredDomainsCsv { get; set; } = string.Empty;

  // Optional "paid" validation pass.
  public bool ValidationEnabled { get; set; } = false;
  public string ValidationTier { get; set; } = "openai-standard";
}
