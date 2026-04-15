using System.Data;
using System.Text.RegularExpressions;
using Core.Infrastructure.Ai;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class ChatToolsService(
  UrlTextExtractionService urlTextExtractionService,
  PdfTextExtractionService pdfTextExtractionService,
  AiOptions options,
  WebSearchService webSearchService,
  ILogger<ChatToolsService> logger)
{
  private static readonly Regex UrlRegex = new(@"https?://[^\s]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
  private static readonly Regex MathCommandRegex = new(@"(?i)(?:calculate|calc|solve|what\s+is)\s*[:\-]?\s*([0-9\.\+\-\*\/\(\)\%\s]+)", RegexOptions.Compiled);
  private readonly UrlTextExtractionService _urlTextExtractionService = urlTextExtractionService;
  private readonly PdfTextExtractionService _pdfTextExtractionService = pdfTextExtractionService;
  private readonly AiOptions _options = options;
  private readonly WebSearchService _webSearchService = webSearchService;
  private readonly ILogger<ChatToolsService> _logger = logger;

  public async Task<ChatToolContext> BuildAsync(string message, bool includeWeb, int webLimit, CancellationToken ct = default)
  {
    var tools = new List<ChatToolUsage>
    {
      new("datetime", "ok", $"utc={DateTimeOffset.UtcNow:O}")
    };

    string? calculatorResult = null;
    if (TryEvaluateMath(message, out var result))
    {
      calculatorResult = result;
      tools.Add(new ChatToolUsage("calculator", "ok", result));
    }

    var urlSources = await ExtractUrlSourcesAsync(message, ct);
    if (urlSources.Count > 0)
    {
      tools.Add(new ChatToolUsage("url-reader", "ok", $"read {urlSources.Count} url(s)"));
    }

    IReadOnlyList<WebSearchResult> webResults = Array.Empty<WebSearchResult>();
    if (includeWeb)
    {
      webResults = await _webSearchService.SearchAsync(message, webLimit, ct);
      tools.Add(new ChatToolUsage("web-search", "ok", $"results={webResults.Count}"));
    }
    else
    {
      tools.Add(new ChatToolUsage("web-search", "skipped", "includeWeb=false"));
    }

    return new ChatToolContext(calculatorResult, webResults, urlSources, tools);
  }

  private async Task<List<WebSearchResult>> ExtractUrlSourcesAsync(string message, CancellationToken ct)
  {
    var urls = UrlRegex.Matches(message ?? string.Empty)
      .Select(x => x.Value.TrimEnd('.', ',', ';', ')', ']', '}'))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .Take(2)
      .ToList();

    var results = new List<WebSearchResult>(urls.Count);
    if (urls.Count == 0)
    {
      return results;
    }

    foreach (var url in urls)
    {
      try
      {
        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
        {
          continue;
        }

        // Probe content-type so we can handle PDFs (and also apply SSRF guard via the extraction services).
        var probe = await _urlTextExtractionService.ProbeAsync(url, ct);
        var mediaType = probe.MediaType ?? string.Empty;

        if (mediaType.Contains("pdf", StringComparison.OrdinalIgnoreCase) ||
            url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
          // Keep this cap intentionally smaller than ingestion to avoid massive PDFs blowing up chat prompts.
          var maxBytes = Math.Min(_options.MaxFileSizeBytes, 10 * 1024 * 1024);
          var pdf = await _pdfTextExtractionService.ExtractAsync(url, maxBytes, ct);
          var text = (pdf.Text ?? string.Empty).Trim();
          if (string.IsNullOrWhiteSpace(text))
          {
            continue;
          }

          var title = !string.IsNullOrWhiteSpace(probe.FileName) ? probe.FileName! : url;
          var snippet = text.Length > 1200 ? text[..1200] : text;
          results.Add(new WebSearchResult(title, url, snippet));
        }
        else
        {
          var extracted = await _urlTextExtractionService.ExtractAsync(url, ct);
          var text = (extracted.Text ?? string.Empty).Trim();
          if (string.IsNullOrWhiteSpace(text))
          {
            continue;
          }

          var title = url;
          var snippet = text.Length > 800 ? text[..800] : text;
          results.Add(new WebSearchResult(title, url, snippet));
        }
      }
      catch (Exception ex)
      {
        _logger.LogDebug(ex, "URL tool failed for {url}", url);
      }
    }

    return results;
  }

  private static bool TryEvaluateMath(string message, out string result)
  {
    result = string.Empty;
    var input = message?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(input))
    {
      return false;
    }

    var expr = ExtractMathExpression(input);
    if (string.IsNullOrWhiteSpace(expr))
    {
      return false;
    }

    try
    {
      var table = new DataTable();
      var value = table.Compute(expr, string.Empty);
      result = $"{expr} = {Convert.ToString(value) ?? "0"}";
      return true;
    }
    catch
    {
      return false;
    }
  }

  private static string? ExtractMathExpression(string input)
  {
    var match = MathCommandRegex.Match(input);
    if (match.Success)
    {
      return SanitizeMath(match.Groups[1].Value);
    }

    // If full message looks like an expression, evaluate directly.
    if (Regex.IsMatch(input, @"^[0-9\.\+\-\*\/\(\)\%\s]+$"))
    {
      return SanitizeMath(input);
    }

    return null;
  }

  private static string SanitizeMath(string value)
    => Regex.Replace(value, @"[^0-9\.\+\-\*\/\(\)\%\s]", string.Empty).Trim();

  // HTML parsing is delegated to UrlTextExtractionService (safer + consistent + size-limited).
}

public sealed record ChatToolContext(
  string? CalculatorResult,
  IReadOnlyList<WebSearchResult> WebResults,
  IReadOnlyList<WebSearchResult> UrlSources,
  IReadOnlyList<ChatToolUsage> ToolsUsed
);
