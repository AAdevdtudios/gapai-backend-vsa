using System.Net.Http.Json;
using System.Text.Json;

namespace Core.Infrastructure.Ai;

public sealed class GeminiAiClient : IAiClient
{
  private readonly HttpClient _httpClient;
  private readonly string _chatModel;
  private readonly string _embeddingModel;
  private readonly string _apiKey;
  private readonly double _temperature;
  private readonly int _maxTokens;
  private readonly ILogger<GeminiAiClient> _logger;

  public GeminiAiClient(
    HttpClient httpClient,
    ILogger<GeminiAiClient> logger,
    AiOptions options)
  {
    _httpClient = httpClient;
    _logger = logger;
    _chatModel = string.IsNullOrWhiteSpace(options.GeminiStandardModel) ? "gemini-1.5-flash" : options.GeminiStandardModel;
    _embeddingModel = string.IsNullOrWhiteSpace(options.GeminiEmbeddingModel) ? "text-embedding-004" : options.GeminiEmbeddingModel;
    _temperature = options.ChatTemperature;
    _maxTokens = options.ChatMaxTokens;
    _apiKey = options.GeminiApiKey ?? throw new InvalidOperationException("Gemini API key not configured");

    _httpClient.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
    _httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(10, options.RequestTimeoutSeconds));
  }

  public async Task<string> ChatJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
  {
    try
    {
      // Gemini doesn't have a "response_format=json" equivalent we rely on here, so enforce via prompt.
      // Callers already provide strict JSON system prompts; we add a final hard requirement.
      var prompt = $"{systemPrompt}\n\nUser:\n{userPrompt}\n\nHard requirement: return ONLY valid JSON. No markdown. No extra text.";

      var request = new
      {
        contents = new[]
        {
          new
          {
            role = "user",
            parts = new[]
            {
              new { text = prompt }
            }
          }
        },
        generationConfig = new
        {
          temperature = _temperature,
          maxOutputTokens = _maxTokens
        }
      };

      var url = $"v1beta/models/{_chatModel}:generateContent?key={_apiKey}";
      using var response = await _httpClient.PostAsJsonAsync(url, request, ct);
      response.EnsureSuccessStatusCode();

      var json = await response.Content.ReadAsStringAsync(ct);

      using var doc = JsonDocument.Parse(json);
      var text = doc.RootElement
        .GetProperty("candidates")[0]
        .GetProperty("content")
        .GetProperty("parts")[0]
        .GetProperty("text")
        .GetString();

      return (text ?? string.Empty).Trim();
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Gemini chat request failed");
      throw;
    }
  }

  public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
  {
    try
    {
      var request = new
      {
        content = new
        {
          parts = new[]
          {
            new { text }
          }
        }
      };

      var url = $"v1beta/models/{_embeddingModel}:embedContent?key={_apiKey}";
      using var response = await _httpClient.PostAsJsonAsync(url, request, ct);
      response.EnsureSuccessStatusCode();

      var json = await response.Content.ReadAsStringAsync(ct);
      using var doc = JsonDocument.Parse(json);

      var values = doc.RootElement
        .GetProperty("embedding")
        .GetProperty("values")
        .EnumerateArray()
        .Select(x => x.GetSingle())
        .ToArray();

      return values;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Gemini embedding request failed");
      throw;
    }
  }
}

