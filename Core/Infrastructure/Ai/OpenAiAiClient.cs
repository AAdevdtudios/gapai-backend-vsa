using System.Net.Http.Json;

namespace Core.Infrastructure.Ai;

public sealed class OpenAiAiClient : IAiClient
{
  private readonly HttpClient _httpClient;
  private readonly string _model;
  private readonly string _embeddingModel;
  private readonly double _temperature;
  private readonly int _maxTokens;
  private readonly ILogger<OpenAiAiClient> _logger;

  public OpenAiAiClient(
    HttpClient httpClient,
    ILogger<OpenAiAiClient> logger,
    AiOptions options)
  {
    _httpClient = httpClient;
    _logger = logger;
    _model = options.OpenAiModel;
    _embeddingModel = options.OpenAiEmbeddingModel;
    _temperature = options.ChatTemperature;
    _maxTokens = options.ChatMaxTokens;

    var apiKey = options.OpenAiApiKey ?? throw new InvalidOperationException("OpenAI API key not configured");
    _httpClient.BaseAddress = new Uri("https://api.openai.com/v1/");
    _httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(10, options.RequestTimeoutSeconds));
    _httpClient.DefaultRequestHeaders.Remove("Authorization");
    _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {apiKey}");
  }

  public async Task<string> ChatJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
  {
    try
    {
      var request = new
      {
        model = _model,
        messages = new object[]
        {
          new { role = "system", content = systemPrompt },
          new { role = "user", content = userPrompt }
        },
        temperature = _temperature,
        max_tokens = _maxTokens,
        response_format = new { type = "json_object" }
      };

      using var response = await _httpClient.PostAsJsonAsync("chat/completions", request, cancellationToken: ct);
      response.EnsureSuccessStatusCode();

      var content = await response.Content.ReadFromJsonAsync<OpenAiChatResponse>(cancellationToken: ct);
      return content?.Choices?.FirstOrDefault()?.Message?.Content?.Trim() ?? string.Empty;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "OpenAI chat request failed");
      throw;
    }
  }

  public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
  {
    try
    {
      var request = new
      {
        model = _embeddingModel,
        input = text
      };

      using var response = await _httpClient.PostAsJsonAsync("embeddings", request, cancellationToken: ct);
      response.EnsureSuccessStatusCode();

      var content = await response.Content.ReadFromJsonAsync<OpenAiEmbeddingResponse>(cancellationToken: ct);
      return content?.Data?.FirstOrDefault()?.Embedding ?? Array.Empty<float>();
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "OpenAI embedding request failed");
      throw;
    }
  }

  private sealed class OpenAiChatResponse
  {
    public OpenAiChoice[]? Choices { get; set; }
  }

  private sealed class OpenAiChoice
  {
    public OpenAiMessage? Message { get; set; }
  }

  private sealed class OpenAiMessage
  {
    public string? Content { get; set; }
  }

  private sealed class OpenAiEmbeddingResponse
  {
    public OpenAiEmbeddingData[]? Data { get; set; }
  }

  private sealed class OpenAiEmbeddingData
  {
    public float[]? Embedding { get; set; }
  }
}
