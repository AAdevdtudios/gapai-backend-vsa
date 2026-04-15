using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Core.Infrastructure.Ai;

public sealed record ChatProviderDefinition(
  string Tier,
  string Provider,
  string Model,
  bool IsConfigured);

public sealed class ChatProviderRouter(
  IHttpClientFactory httpClientFactory,
  AiOptions options,
  ILogger<ChatProviderRouter> logger)
{
  private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
  private readonly AiOptions _options = options;
  private readonly ILogger<ChatProviderRouter> _logger = logger;

  public IReadOnlyList<ChatProviderDefinition> GetConfiguredProviders()
  {
    var providers = new List<ChatProviderDefinition>
    {
      new("local-basic", "ollama", string.IsNullOrWhiteSpace(_options.LocalBasicModel) ? _options.OllamaChatModel : _options.LocalBasicModel, true),
      new("openai-standard", "openai", _options.OpenAiStandardModel, !string.IsNullOrWhiteSpace(_options.OpenAiApiKey)),
      new("openai-premium", "openai", _options.OpenAiPremiumModel, !string.IsNullOrWhiteSpace(_options.OpenAiApiKey)),
      new("google-standard", "gemini", _options.GeminiStandardModel, !string.IsNullOrWhiteSpace(_options.GeminiApiKey)),
      new("google-premium", "gemini", _options.GeminiPremiumModel, !string.IsNullOrWhiteSpace(_options.GeminiApiKey))
    };

    return providers;
  }

  public bool TryGetProvider(string tier, out ChatProviderDefinition provider)
  {
    provider = GetConfiguredProviders()
      .FirstOrDefault(x => x.Tier.Equals(tier, StringComparison.OrdinalIgnoreCase))
      ?? new ChatProviderDefinition(tier, "unknown", "unknown", false);

    return provider.IsConfigured;
  }

  public async Task<string> ChatJsonAsync(
    ChatProviderDefinition provider,
    string systemPrompt,
    string userPrompt,
    CancellationToken ct = default)
  {
    return provider.Provider.ToLowerInvariant() switch
    {
      "ollama" => await SendOllamaAsync(provider.Model, systemPrompt, userPrompt, ct),
      "openai" => await SendOpenAiAsync(provider.Model, systemPrompt, userPrompt, ct),
      "gemini" => await SendGeminiAsync(provider.Model, systemPrompt, userPrompt, ct),
      _ => throw new InvalidOperationException($"Unsupported provider '{provider.Provider}'.")
    };
  }

  private async Task<string> SendOllamaAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct)
  {
    var client = _httpClientFactory.CreateClient();
    client.BaseAddress = new Uri(_options.OllamaBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(Math.Max(10, _options.RequestTimeoutSeconds));

    var request = new
    {
      model,
      stream = false,
      options = new
      {
        temperature = _options.ChatTemperature,
        num_predict = _options.ChatMaxTokens
      },
      messages = new[]
      {
        new { role = "system", content = systemPrompt },
        new { role = "user", content = userPrompt }
      }
    };

    using var response = await client.PostAsJsonAsync("/api/chat", request, ct);
    response.EnsureSuccessStatusCode();
    var content = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken: ct);
    var text = content?.Message?.Content?.Trim();
    if (string.IsNullOrWhiteSpace(text))
    {
      throw new InvalidOperationException("Ollama returned empty chat content.");
    }

    return text;
  }

  private async Task<string> SendOpenAiAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct)
  {
    if (string.IsNullOrWhiteSpace(_options.OpenAiApiKey))
    {
      throw new InvalidOperationException("OpenAI API key is not configured.");
    }

    var client = _httpClientFactory.CreateClient();
    client.BaseAddress = new Uri("https://api.openai.com/v1/");
    client.Timeout = TimeSpan.FromSeconds(Math.Max(10, _options.RequestTimeoutSeconds));
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _options.OpenAiApiKey);

    var request = new
    {
      model,
      temperature = _options.ChatTemperature,
      max_tokens = _options.ChatMaxTokens,
      messages = new[]
      {
        new { role = "system", content = systemPrompt },
        new { role = "user", content = userPrompt }
      }
    };

    using var response = await client.PostAsJsonAsync("chat/completions", request, ct);
    response.EnsureSuccessStatusCode();

    var content = await response.Content.ReadFromJsonAsync<OpenAiChatResponse>(cancellationToken: ct);
    var text = content?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
    if (string.IsNullOrWhiteSpace(text))
    {
      throw new InvalidOperationException("OpenAI returned empty chat content.");
    }

    return text;
  }

  private async Task<string> SendGeminiAsync(string model, string systemPrompt, string userPrompt, CancellationToken ct)
  {
    if (string.IsNullOrWhiteSpace(_options.GeminiApiKey))
    {
      throw new InvalidOperationException("Gemini API key is not configured.");
    }

    var client = _httpClientFactory.CreateClient();
    client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
    client.Timeout = TimeSpan.FromSeconds(Math.Max(10, _options.RequestTimeoutSeconds));

    var prompt = $"{systemPrompt}\n\nUser question:\n{userPrompt}\n\nReturn plain text only, No Json Should be added except if requested for.";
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
        temperature = _options.ChatTemperature,
        maxOutputTokens = _options.ChatMaxTokens
      }
    };

    var url = $"v1beta/models/{model}:generateContent?key={_options.GeminiApiKey}";
    using var response = await client.PostAsJsonAsync(url, request, ct);
    response.EnsureSuccessStatusCode();
    var json = await response.Content.ReadAsStringAsync(ct);

    try
    {
      using var doc = JsonDocument.Parse(json);
      var text = doc.RootElement
        .GetProperty("candidates")[0]
        .GetProperty("content")
        .GetProperty("parts")[0]
        .GetProperty("text")
        .GetString();

      if (string.IsNullOrWhiteSpace(text))
      {
        throw new InvalidOperationException("Gemini returned empty content.");
      }

      return text.Trim();
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to parse Gemini response");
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
}
