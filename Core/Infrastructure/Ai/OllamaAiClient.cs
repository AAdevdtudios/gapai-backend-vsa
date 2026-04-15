using System.Net.Http.Json;

namespace Core.Infrastructure.Ai;

public sealed class OllamaAiClient : IAiClient
{
  private readonly HttpClient _httpClient;
  private readonly string _chatModel;
  private readonly string _embeddingModel;
  private readonly double _temperature;
  private readonly int _maxTokens;
  private readonly SemaphoreSlim _chatLimiter;
  private readonly ILogger<OllamaAiClient> _logger;

  public OllamaAiClient(
    HttpClient httpClient,
    ILogger<OllamaAiClient> logger,
    AiOptions options)
  {
    _httpClient = httpClient;
    _logger = logger;
    _chatModel = options.OllamaChatModel;
    _embeddingModel = options.OllamaEmbeddingModel;
    _temperature = options.ChatTemperature;
    _maxTokens = options.ChatMaxTokens;
    var limit = Math.Max(1, options.OllamaMaxConcurrentChat);
    _chatLimiter = new SemaphoreSlim(limit, limit);

    _httpClient.BaseAddress = new Uri(options.OllamaBaseUrl);
    _httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(10, options.RequestTimeoutSeconds));
  }

  public async Task<string> ChatJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
  {
    await _chatLimiter.WaitAsync(ct);
    try
    {
      var request = new
      {
        model = _chatModel,
        stream = false,
        keep_alive = "10m",
        options = new
        {
          temperature = _temperature,
          num_predict = _maxTokens,
          top_p = 0.9
        },
        messages = new[]
        {
          new { role = "system", content = systemPrompt },
          new { role = "user", content = userPrompt }
        }
      };

      using var response = await _httpClient.PostAsJsonAsync("/api/chat", request, ct);
      response.EnsureSuccessStatusCode();

      var content = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken: ct);
      return (content?.Message?.Content ?? string.Empty).Trim();
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Ollama chat request failed");
      throw;
    }
    finally
    {
      _chatLimiter.Release();
    }
  }

  public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
  {
    try
    {
      var request = new
      {
        model = _embeddingModel,
        prompt = text
      };

      using var response = await _httpClient.PostAsJsonAsync("/api/embeddings", request, ct);
      response.EnsureSuccessStatusCode();

      var content = await response.Content.ReadFromJsonAsync<OllamaEmbeddingResponse>(cancellationToken: ct);
      return content?.Embedding ?? Array.Empty<float>();
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Ollama embedding request failed");
      throw;
    }
  }

  private sealed class OllamaChatResponse
  {
    public OllamaMessage? Message { get; set; }
  }

  private sealed class OllamaMessage
  {
    public string? Content { get; set; }
  }

  private sealed class OllamaEmbeddingResponse
  {
    public float[]? Embedding { get; set; }
  }
}
