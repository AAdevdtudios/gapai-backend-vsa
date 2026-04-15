using System.Net.Http.Json;
using System.Text.Json;
using Core.Infrastructure.Ai;

namespace Core.Infrastructure.Persistence.Adaptive;

public sealed class LibraryInsightAiClient(HttpClient httpClient, AiOptions aiOptions, ILogger<LibraryInsightAiClient> logger)
{
  private readonly HttpClient _httpClient = httpClient;
  private readonly AiOptions _aiOptions = aiOptions;
  private readonly ILogger<LibraryInsightAiClient> _logger = logger;

  public async Task<(string Heading, string Summary, string[] Keywords, double Difficulty, double Questionability)> AnalyzeSegmentAsync(
    string text,
    int segmentIndex,
    CancellationToken ct = default)
  {
    if (_aiOptions.Provider.Equals("ollama", StringComparison.OrdinalIgnoreCase))
    {
      return await AnalyzeWithOllamaAsync(text, segmentIndex, ct);
    }

    return Fallback(text, segmentIndex);
  }

  private async Task<(string Heading, string Summary, string[] Keywords, double Difficulty, double Questionability)> AnalyzeWithOllamaAsync(
    string text,
    int segmentIndex,
    CancellationToken ct)
  {
    try
    {
      _httpClient.BaseAddress = new Uri(_aiOptions.OllamaBaseUrl);
      _httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(10, _aiOptions.RequestTimeoutSeconds));

      var request = new
      {
        model = _aiOptions.OllamaLightModel,
        stream = false,
        options = new
        {
          temperature = 0.1,
          num_predict = 250
        },
        messages = new[]
        {
          new { role = "system", content = "Return ONLY JSON: {\"heading\":\"...\",\"summary\":\"...\",\"keywords\":[\"...\"],\"difficulty\":0.0-1.0,\"questionability\":0.0-1.0}" },
          new { role = "user", content = $"Analyze this segment for study-question generation. SegmentIndex:{segmentIndex}\n{text}" }
        }
      };

      using var response = await _httpClient.PostAsJsonAsync("/api/chat", request, ct);
      response.EnsureSuccessStatusCode();

      var content = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken: ct);
      var raw = content?.Message?.Content?.Trim() ?? string.Empty;

      var parsed = Parse(raw);
      return parsed ?? Fallback(text, segmentIndex);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Insight analysis failed, fallback used for segment {segmentIndex}", segmentIndex);
      return Fallback(text, segmentIndex);
    }
  }

  private static (string Heading, string Summary, string[] Keywords, double Difficulty, double Questionability)? Parse(string input)
  {
    var json = input;
    if (!json.StartsWith('{'))
    {
      var start = json.IndexOf('{');
      var end = json.LastIndexOf('}');
      if (start >= 0 && end > start)
      {
        json = json[start..(end + 1)];
      }
    }

    var model = JsonSerializer.Deserialize<InsightJson>(json, new JsonSerializerOptions
    {
      PropertyNameCaseInsensitive = true
    });

    if (model is null || string.IsNullOrWhiteSpace(model.Summary))
    {
      return null;
    }

    var keywords = (model.Keywords ?? Array.Empty<string>())
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Select(x => x.Trim())
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .Take(8)
      .ToArray();

    return (
      string.IsNullOrWhiteSpace(model.Heading) ? "Key Segment" : model.Heading.Trim(),
      model.Summary.Trim(),
      keywords,
      Math.Clamp(model.Difficulty, 0, 1),
      Math.Clamp(model.Questionability, 0, 1));
  }

  private static (string Heading, string Summary, string[] Keywords, double Difficulty, double Questionability) Fallback(string text, int segmentIndex)
  {
    var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var heading = $"Segment {segmentIndex + 1}";
    var summary = text.Length > 260 ? text[..260] : text;
    var keywords = words
      .Where(w => w.Length > 4)
      .Select(w => w.Trim('.', ',', ';', ':', '?', '!').ToLowerInvariant())
      .Where(w => w.Length > 3)
      .Distinct()
      .Take(6)
      .ToArray();

    return (heading, summary, keywords, 0.5, 0.6);
  }

  private sealed class OllamaChatResponse
  {
    public OllamaMessage? Message { get; set; }
  }

  private sealed class OllamaMessage
  {
    public string? Content { get; set; }
  }

  private sealed class InsightJson
  {
    public string? Heading { get; set; }
    public string? Summary { get; set; }
    public string[]? Keywords { get; set; }
    public double Difficulty { get; set; }
    public double Questionability { get; set; }
  }
}
