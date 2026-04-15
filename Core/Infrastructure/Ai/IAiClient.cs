namespace Core.Infrastructure.Ai;

/// <summary>
/// Abstraction for AI providers (Ollama, OpenAI, etc.)
/// </summary>
public interface IAiClient
{
  /// <summary>
  /// Send a chat request and get JSON response (STRICT JSON, no markdown)
  /// </summary>
  Task<string> ChatJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);

  /// <summary>
  /// Generate embeddings for text (used in RAG)
  /// </summary>
  Task<float[]> EmbedAsync(string text, CancellationToken ct = default);
}
