namespace Core.Infrastructure.Ai;

public sealed class AiOptions
{
  public const string SectionName = "Ai";

  public string Provider { get; set; } = "ollama";

  public string OllamaBaseUrl { get; set; } = "http://localhost:11434";
  public string OllamaChatModel { get; set; } = "qwen2.5:7b-instruct";
  public string OllamaLightModel { get; set; } = "qwen2.5:1.5b";
  public string OllamaEmbeddingModel { get; set; } = "nomic-embed-text";
  public int OllamaMaxConcurrentChat { get; set; } = 2;

  public string? OpenAiApiKey { get; set; }
  public string OpenAiModel { get; set; } = "gpt-4o-mini";
  public string OpenAiStandardModel { get; set; } = "gpt-4o-mini";
  public string OpenAiPremiumModel { get; set; } = "gpt-4.1";
  public string OpenAiEmbeddingModel { get; set; } = "text-embedding-3-small";

  public string? GeminiApiKey { get; set; }
  public string GeminiStandardModel { get; set; } = "gemini-1.5-flash";
  public string GeminiPremiumModel { get; set; } = "gemini-1.5-pro";
  public string GeminiEmbeddingModel { get; set; } = "text-embedding-004";

  public string LocalBasicModel { get; set; } = "qwen2.5:7b-instruct";
  public string ChatAccessTier { get; set; } = "local-basic";

  public int RequestTimeoutSeconds { get; set; } = 60;
  public double ChatTemperature { get; set; } = 0.2;
  public int ChatMaxTokens { get; set; } = 1200;
  public int WebSearchMaxResults { get; set; } = 5;
  public int ChatQualityMinScore { get; set; } = 70;
  public int ChatQualityRetries { get; set; } = 1;

  public int ChunkSize { get; set; } = 1000;
  public int ChunkOverlap { get; set; } = 150;
  public int TopK { get; set; } = 5;
  public float SimilarityThreshold { get; set; } = 0.5f;

  public long MaxFileSizeBytes { get; set; } = 50 * 1024 * 1024;
  public int MaxUrlBytes { get; set; } = 2 * 1024 * 1024;
  public int MaxUrlContentChars { get; set; } = 20000;
  public int MinUrlContentChars { get; set; } = 200;
}
