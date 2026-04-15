using System.Text.Json;
using Core.Domain.Entities;
using Core.Infrastructure.Ai;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class AiChatService
{
  private readonly AppDbContext _db;
  private readonly IAiClient _aiClient;
  private readonly ChatToolsService _chatTools;
  private readonly ChatProviderRouter _chatProviderRouter;
  private readonly AiOptions _options;
  private readonly ILogger<AiChatService> _logger;

  public AiChatService(
    AppDbContext db,
    IAiClient aiClient,
    ChatToolsService chatTools,
    ChatProviderRouter chatProviderRouter,
    AiOptions options,
    ILogger<AiChatService> logger)
  {
    _db = db;
    _aiClient = aiClient;
    _chatTools = chatTools;
    _chatProviderRouter = chatProviderRouter;
    _options = options;
    _logger = logger;
  }

  public async Task<ChatResponse?> ChatAsync(
    CurrentUser actor,
    ChatRequest request,
    CancellationToken ct = default)
  {
    var attempt = await TryChatAsync(actor, request, ct);
    return attempt.Data;
  }

  public async Task<(bool Success, string Message, ChatResponse? Data)> TryChatAsync(
    CurrentUser actor,
    ChatRequest request,
    CancellationToken ct = default)
  {
    try
    {
      var libraryItem = await _db.LibraryItems
        .AsNoTracking()
        .FirstOrDefaultAsync(x =>
          x.Id == request.LibraryItemId &&
          x.OwnerUserId == actor.UserId &&
          !x.IsDeleted, ct);

      if (libraryItem is null)
      {
        return (false, "Library item not found or access denied.", null);
      }

      // Prevent "empty context" answers being mistaken as library-grounded answers.
      var requiresIngestionReady = libraryItem.LibraryItemType is LibraryItemType.Docs or LibraryItemType.Url;
      if (requiresIngestionReady && libraryItem.IngestionStatus != LibraryIngestionStatus.Ready)
      {
        return (false, $"Library content is not ready (status: {libraryItem.IngestionStatus}).", null);
      }

      if (libraryItem.LibraryItemType == LibraryItemType.Note && string.IsNullOrWhiteSpace(libraryItem.Content))
      {
        return (false, "Note has no content.", null);
      }

      var hasChunks = await _db.LibraryChunks
        .AsNoTracking()
        .AnyAsync(x => x.OwnerUserId == actor.UserId && x.LibraryItemId == request.LibraryItemId, ct);

      if (!hasChunks && !request.IncludeWeb)
      {
        return (false, "No processed library context is available yet. Please wait for ingestion to finish.", null);
      }

      var response = await ChatInternalAsync(actor, request, ct);
      return response is null
        ? (false, "Failed to process chat request.", null)
        : (true, "OK", response);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Chat request failed");
      return (false, "Failed to process chat request.", null);
    }
  }

  private async Task<ChatResponse?> ChatInternalAsync(
    CurrentUser actor,
    ChatRequest request,
    CancellationToken ct)
  {
    var session = await GetOrCreateSessionAsync(actor, request, ct);

    var relevantChunks = await RetrieveRelevantChunksAsync(
      request.LibraryItemId,
      actor.UserId,
      request.Message,
      ct);

    var toolContext = await _chatTools.BuildAsync(request.Message, request.IncludeWeb, _options.WebSearchMaxResults, ct);
    var webResults = MergeSources(toolContext.UrlSources, toolContext.WebResults);
    var explanationMode = IsExplanationQuery(request.Message);
    var systemPrompt = BuildSystemPrompt(relevantChunks, webResults, toolContext, explanationMode);
    var requestedTier = string.IsNullOrWhiteSpace(request.AiTier) ? _options.ChatAccessTier : request.AiTier.Trim();
    if (!_chatProviderRouter.TryGetProvider(requestedTier, out var provider))
    {
      throw new InvalidOperationException($"Chat provider tier '{requestedTier}' is not configured.");
    }

    var jsonResponse = await _chatProviderRouter.ChatJsonAsync(provider, systemPrompt, request.Message, ct);
    var parsed = ParseChatResponse(jsonResponse);
    var rawAnswer = !string.IsNullOrWhiteSpace(parsed.Answer) ? parsed.Answer! : jsonResponse;
    var answer = NormalizeAnswerForDisplay(rawAnswer, request.Message);

    IReadOnlyList<ChunkCitation> citations = BuildCitations(relevantChunks, parsed.CitationChunkIds ?? Array.Empty<int>());
    IReadOnlyList<WebCitation> sources = request.IncludeWeb
      ? BuildWebCitations(webResults, parsed.WebSourceIndexes ?? Array.Empty<int>())
      : Array.Empty<WebCitation>();
    var quality = EvaluateQuality(answer, explanationMode, citations.Count, sources.Count);
    var toolsUsed = toolContext.ToolsUsed.ToList();
    toolsUsed.Add(new ChatToolUsage("quality-gate", quality.Passed ? "ok" : "low", $"score={quality.Score}; issues={string.Join(", ", quality.Issues)}"));

    if (!quality.Passed && _options.ChatQualityRetries > 0)
    {
      var repaired = await TryRepairAnswerAsync(provider, systemPrompt, request.Message, answer, quality, explanationMode, ct);
      var repairedParsed = ParseChatResponse(repaired);
      var repairedAnswer = string.IsNullOrWhiteSpace(repairedParsed.Answer) ? answer : repairedParsed.Answer;
      var repairedCitations = BuildCitations(relevantChunks, repairedParsed.CitationChunkIds ?? Array.Empty<int>());
      var repairedSources = BuildWebCitations(webResults, repairedParsed.WebSourceIndexes ?? Array.Empty<int>());
      var repairedQuality = EvaluateQuality(repairedAnswer, explanationMode, repairedCitations.Count, repairedSources.Count);
      if (repairedQuality.Score > quality.Score)
      {
        answer = repairedAnswer;
        citations = repairedCitations;
        sources = repairedSources;
        quality = repairedQuality;
        toolsUsed.Add(new ChatToolUsage("quality-repair", "ok", $"score improved to {quality.Score}"));
      }
      else
      {
        toolsUsed.Add(new ChatToolUsage("quality-repair", "skipped", "repair did not improve output"));
      }
    }

    await _db.LibraryChatMessages.AddAsync(new LibraryChatMessage
    {
      SessionId = session.Id,
      Role = ChatMessageRole.User,
      Content = request.Message
    }, ct);

    await _db.LibraryChatMessages.AddAsync(new LibraryChatMessage
    {
      SessionId = session.Id,
      Role = ChatMessageRole.Assistant,
      Content = answer
    }, ct);

    session.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    return new ChatResponse(session.Id, answer, citations, requestedTier, sources, toolsUsed);
  }

  private async Task<LibraryChatSession> GetOrCreateSessionAsync(
    CurrentUser actor,
    ChatRequest request,
    CancellationToken ct)
  {
    if (request.SessionId.HasValue && request.SessionId.Value != Guid.Empty)
    {
      var existing = await _db.LibraryChatSessions
        .SingleOrDefaultAsync(x =>
          x.Id == request.SessionId.Value &&
          x.OwnerUserId == actor.UserId, ct);

      if (existing is null || existing.LibraryItemId != request.LibraryItemId)
      {
        throw new InvalidOperationException("Session not found for this library item.");
      }

      return existing;
    }

    var session = new LibraryChatSession
    {
      OwnerUserId = actor.UserId,
      LibraryItemId = request.LibraryItemId,
      Title = request.Message.Length > 80 ? request.Message[..80] : request.Message,
      UpdatedAtUtc = DateTimeOffset.UtcNow,
      CreatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.LibraryChatSessions.AddAsync(session, ct);
    await _db.SaveChangesAsync(ct);

    return session;
  }

  private async Task<List<LibraryChunk>> RetrieveRelevantChunksAsync(
    Guid libraryItemId,
    Guid ownerUserId,
    string query,
    CancellationToken ct)
  {
    var queryEmbedding = await _aiClient.EmbedAsync(query, ct);
    if (queryEmbedding.Length == 0)
    {
      return new List<LibraryChunk>();
    }

    var chunks = await _db.LibraryChunks
      .AsNoTracking()
      .Where(x => x.LibraryItemId == libraryItemId && x.OwnerUserId == ownerUserId)
      .ToListAsync(ct);

    var scored = chunks
      .Where(c => c.Embedding is { Length: > 0 } && c.Embedding!.Length == queryEmbedding.Length)
      .Select(c => new
      {
        Chunk = c,
        Score = CosineSimilarity(queryEmbedding, c.Embedding!)
      })
      .Where(x => x.Score >= _options.SimilarityThreshold)
      .OrderByDescending(x => x.Score)
      .Take(_options.TopK)
      .Select(x => x.Chunk)
      .ToList();

    return scored;
  }

  private static string BuildContextText(IReadOnlyList<LibraryChunk> chunks)
  {
    if (chunks.Count == 0)
    {
      return "No context chunks available.";
    }

    var parts = chunks.Select((chunk, index) => $"[Chunk {index + 1}]\n{chunk.Text}");
    return string.Join("\n\n", parts);
  }

  private static string BuildWebContextText(IReadOnlyList<WebSearchResult> webResults)
  {
    if (webResults.Count == 0)
    {
      return "No web results available.";
    }

    var parts = webResults.Select((result, index) =>
      $"[Web {index + 1}]\nTitle: {result.Title}\nUrl: {result.Url}\nSnippet: {result.Snippet}");
    return string.Join("\n\n", parts);
  }

  private static string BuildSystemPrompt(
    IReadOnlyList<LibraryChunk> chunks,
    IReadOnlyList<WebSearchResult> webResults,
    ChatToolContext toolContext,
    bool explanationMode)
  {
    var context = BuildContextText(chunks);
    var webContext = BuildWebContextText(webResults);
    var toolOutputs = BuildToolOutputText(toolContext);
    var answerStyle = explanationMode
      ? "Because this is an explanation-style query, the answer MUST use sections with these exact headings: Summary, Key Concepts, How It Connects, Example, Why It Matters."
      : "For non-explanation queries, answer directly and concisely.";

    return "You are a helpful assistant.\n" +
           "Priority order:\n" +
           "1) Use provided library context when relevant.\n" +
           "2) If needed, use provided web snippets and cite them.\n" +
           "3) If still missing, answer from general knowledge and clearly say it may be incomplete.\n" +
           "4) Use tool outputs when directly relevant.\n" +
           answerStyle + "\n" +
           "Do not mention internal rules.\n" +
           "Return plain text only. Never return JSON, XML, or code blocks.\n" +
           "Tool outputs:\n" +
           toolOutputs + "\n\n" +
           "Library context:\n" +
           context + "\n\n" +
           "Web results:\n" +
           webContext;
  }

  private async Task<string> TryRepairAnswerAsync(
    ChatProviderDefinition provider,
    string systemPrompt,
    string originalQuestion,
    string draftAnswer,
    QualityResult quality,
    bool explanationMode,
    CancellationToken ct)
  {
    var repairInstruction =
      "Repair the previous answer and improve weak areas.\n" +
      $"Original question: {originalQuestion}\n" +
      $"Current answer quality score: {quality.Score}\n" +
      $"Issues: {string.Join("; ", quality.Issues)}\n" +
      "Keep facts consistent with provided context/sources.\n" +
      (explanationMode
        ? "Must include sections: Summary, Key Concepts, How It Connects, Example, Why It Matters.\n"
        : string.Empty) +
      "Return plain text only. Never return JSON or code blocks.\n" +
      $"Draft answer:\n{draftAnswer}";

    return await _chatProviderRouter.ChatJsonAsync(provider, systemPrompt, repairInstruction, ct);
  }

  private bool IsQualityPassed(QualityResult result)
    => result.Score >= Math.Clamp(_options.ChatQualityMinScore, 0, 100);

  private QualityResult EvaluateQuality(string answer, bool explanationMode, int citationCount, int sourceCount)
  {
    var score = 100;
    var issues = new List<string>();
    var normalized = answer?.Trim() ?? string.Empty;

    if (string.IsNullOrWhiteSpace(normalized))
    {
      return new QualityResult(0, false, ["empty answer"]);
    }

    if (normalized.Length < 220)
    {
      score -= 20;
      issues.Add("too short");
    }

    if (citationCount + sourceCount == 0)
    {
      score -= 15;
      issues.Add("no grounded citations/sources");
    }

    if (explanationMode)
    {
      var headings = new[] { "Summary", "Key Concepts", "How It Connects", "Example", "Why It Matters" };
      var found = headings.Count(h => normalized.Contains(h, StringComparison.OrdinalIgnoreCase));
      if (found < 4)
      {
        score -= 25;
        issues.Add("missing explanation structure");
      }

      if (normalized.Split('.', StringSplitOptions.RemoveEmptyEntries).Length < 5)
      {
        score -= 15;
        issues.Add("low depth");
      }
    }

    score = Math.Clamp(score, 0, 100);
    return new QualityResult(score, IsQualityPassed(new QualityResult(score, false, issues)), issues);
  }

  private sealed record QualityResult(
    int Score,
    bool Passed,
    IReadOnlyList<string> Issues
  );

  private static string BuildToolOutputText(ChatToolContext toolContext)
  {
    var outputs = new List<string> { $"currentUtc: {DateTimeOffset.UtcNow:O}" };
    if (!string.IsNullOrWhiteSpace(toolContext.CalculatorResult))
    {
      outputs.Add($"calculator: {toolContext.CalculatorResult}");
    }

    if (toolContext.UrlSources.Count > 0)
    {
      outputs.Add($"urlReader: {toolContext.UrlSources.Count} url(s) parsed");
    }

    return string.Join("\n", outputs);
  }

  private static bool IsExplanationQuery(string message)
  {
    if (string.IsNullOrWhiteSpace(message))
    {
      return false;
    }

    var normalized = message.Trim().ToLowerInvariant();
    return normalized.Contains("explain")
      || normalized.Contains("general explanation")
      || normalized.Contains("what is")
      || normalized.Contains("describe")
      || normalized.Contains("break down")
      || normalized.Contains("teach me");
  }

  private static ChatResponseJson ParseChatResponse(string jsonResponse)
  {
    var trimmed = (jsonResponse ?? string.Empty).Trim();
    if (string.IsNullOrWhiteSpace(trimmed))
    {
      return new ChatResponseJson { Answer = "No response generated", CitationChunkIds = Array.Empty<int>() };
    }

    try
    {
      var jsonString = ExtractFirstJsonObject(trimmed);
      var parsed = JsonSerializer.Deserialize<ChatResponseJson>(
        jsonString,
        new JsonSerializerOptions
        {
          PropertyNameCaseInsensitive = true,
          AllowTrailingCommas = true
        });

      return parsed ?? new ChatResponseJson { Answer = "No response generated", CitationChunkIds = Array.Empty<int>() };
    }
    catch
    {
      // Fallback: attempt document-level extraction of { answer, citationChunkIds, webSourceIndexes }.
      var fallback = TryParseResponseObject(trimmed);
      if (fallback is not null)
      {
        return fallback;
      }

      // Some providers may ignore JSON-only instruction. Fallback to plain-text answer.
      return new ChatResponseJson
      {
        Answer = trimmed,
        CitationChunkIds = Array.Empty<int>()
      };
    }
  }

  private static string ExtractFirstJsonObject(string input)
  {
    var trimmed = input.Trim();
    if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
    {
      return trimmed;
    }

    var start = trimmed.IndexOf('{');
    var end = trimmed.LastIndexOf('}');
    if (start < 0 || end <= start)
    {
      throw new JsonException("Could not find JSON object in AI response.");
    }

    return trimmed[start..(end + 1)];
  }

  private static string NormalizeAnswerForDisplay(string answer, string userPrompt)
  {
    if (string.IsNullOrWhiteSpace(answer))
    {
      return answer;
    }

    var trimmed = answer.Trim();

    // If answer itself is a JSON object wrapper, unwrap to `answer`.
    var wrapped = TryParseResponseObject(trimmed);
    if (wrapped is not null && !string.IsNullOrWhiteSpace(wrapped.Answer))
    {
      return wrapped.Answer!;
    }

    // Convert newline-delimited JSON question objects into a readable list.
    if (LooksLikeJsonQuestionLines(trimmed))
    {
      var readable = ParseQuestionLines(trimmed);
      if (!string.IsNullOrWhiteSpace(readable))
      {
        return readable;
      }
    }

    // Convert JSON array of question objects into readable list.
    if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
    {
      var readable = ParseQuestionArray(trimmed);
      if (!string.IsNullOrWhiteSpace(readable))
      {
        return readable;
      }
    }

    return answer;
  }

  private static ChatResponseJson? TryParseResponseObject(string text)
  {
    try
    {
      var candidate = ExtractFirstJsonObject(text);
      using var doc = JsonDocument.Parse(candidate, new JsonDocumentOptions
      {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
      });

      if (doc.RootElement.ValueKind != JsonValueKind.Object)
      {
        return null;
      }

      var answer = doc.RootElement.TryGetProperty("answer", out var answerElement) && answerElement.ValueKind == JsonValueKind.String
        ? answerElement.GetString()
        : null;

      var citationChunkIds = ReadIntArray(doc.RootElement, "citationChunkIds");
      var webSourceIndexes = ReadIntArray(doc.RootElement, "webSourceIndexes");

      if (string.IsNullOrWhiteSpace(answer) && citationChunkIds.Length == 0 && webSourceIndexes.Length == 0)
      {
        return null;
      }

      return new ChatResponseJson
      {
        Answer = answer,
        CitationChunkIds = citationChunkIds,
        WebSourceIndexes = webSourceIndexes
      };
    }
    catch
    {
      return null;
    }
  }

  private static int[] ReadIntArray(JsonElement root, string property)
  {
    if (!root.TryGetProperty(property, out var arrayElement) || arrayElement.ValueKind != JsonValueKind.Array)
    {
      return Array.Empty<int>();
    }

    var values = new List<int>();
    foreach (var item in arrayElement.EnumerateArray())
    {
      if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number))
      {
        values.Add(number);
      }
    }

    return values.ToArray();
  }

  private static bool LooksLikeJsonQuestionLines(string text)
  {
    var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (lines.Length < 2)
    {
      return false;
    }

    return lines.Take(Math.Min(4, lines.Length)).All(x => x.StartsWith('{') && x.EndsWith('}'));
  }

  private static string? ParseQuestionLines(string text)
  {
    var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var questions = new List<string>();

    foreach (var line in lines)
    {
      if (!line.StartsWith('{') || !line.EndsWith('}'))
      {
        continue;
      }

      try
      {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        if (root.TryGetProperty("question", out var q) && q.ValueKind == JsonValueKind.String)
        {
          var value = q.GetString()?.Trim();
          if (!string.IsNullOrWhiteSpace(value))
          {
            questions.Add(value);
          }
        }
      }
      catch
      {
        // Ignore malformed line.
      }
    }

    if (questions.Count == 0)
    {
      return null;
    }

    return string.Join('\n', questions.Select((q, i) => $"{i + 1}. {q}"));
  }

  private static string? ParseQuestionArray(string text)
  {
    try
    {
      using var doc = JsonDocument.Parse(text);
      if (doc.RootElement.ValueKind != JsonValueKind.Array)
      {
        return null;
      }

      var questions = new List<string>();
      foreach (var element in doc.RootElement.EnumerateArray())
      {
        if (element.TryGetProperty("question", out var q) && q.ValueKind == JsonValueKind.String)
        {
          var value = q.GetString()?.Trim();
          if (!string.IsNullOrWhiteSpace(value))
          {
            questions.Add(value);
          }
        }
      }

      if (questions.Count == 0)
      {
        return null;
      }

      return string.Join('\n', questions.Select((q, i) => $"{i + 1}. {q}"));
    }
    catch
    {
      return null;
    }
  }

  private static IReadOnlyList<ChunkCitation> BuildCitations(IReadOnlyList<LibraryChunk> chunks, IReadOnlyCollection<int> citationIndexes)
  {
    if (chunks.Count == 0 || citationIndexes.Count == 0)
    {
      return Array.Empty<ChunkCitation>();
    }

    var set = citationIndexes.ToHashSet();
    var results = new List<ChunkCitation>();

    for (var i = 0; i < chunks.Count; i++)
    {
      if (!set.Contains(i + 1))
      {
        continue;
      }

      var chunk = chunks[i];
      var snippet = chunk.Text.Length > 180 ? chunk.Text[..180] : chunk.Text;
      results.Add(new ChunkCitation(chunk.Id, snippet));
    }

    return results;
  }

  private static IReadOnlyList<WebCitation> BuildWebCitations(
    IReadOnlyList<WebSearchResult> sources,
    IReadOnlyCollection<int> sourceIndexes)
  {
    if (sources.Count == 0)
    {
      return Array.Empty<WebCitation>();
    }

    var selectedIndexes = sourceIndexes.Count > 0
      ? sourceIndexes.Where(x => x > 0).ToHashSet()
      : Enumerable.Range(1, Math.Min(3, sources.Count)).ToHashSet();

    var results = new List<WebCitation>();
    for (var i = 0; i < sources.Count; i++)
    {
      if (!selectedIndexes.Contains(i + 1))
      {
        continue;
      }

      var source = sources[i];
      if (!Uri.TryCreate(source.Url, UriKind.Absolute, out _))
      {
        continue;
      }

      results.Add(new WebCitation(
        ComputeStableGuid(source.Url),
        source.Url,
        source.Title,
        source.Snippet.Length > 220 ? source.Snippet[..220] : source.Snippet));
    }

    return results;
  }

  private static IReadOnlyList<WebSearchResult> MergeSources(
    IReadOnlyList<WebSearchResult> urlSources,
    IReadOnlyList<WebSearchResult> webSources)
  {
    if (urlSources.Count == 0)
    {
      return webSources;
    }

    if (webSources.Count == 0)
    {
      return urlSources;
    }

    return urlSources
      .Concat(webSources)
      .GroupBy(x => x.Url, StringComparer.OrdinalIgnoreCase)
      .Select(x => x.First())
      .Take(10)
      .ToList();
  }

  private static Guid ComputeStableGuid(string input)
  {
    var bytes = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(input));
    return new Guid(bytes);
  }

  private static float CosineSimilarity(float[] a, float[] b)
  {
    if (a.Length != b.Length || a.Length == 0)
    {
      return 0f;
    }

    var dot = 0f;
    var magA = 0f;
    var magB = 0f;

    for (var i = 0; i < a.Length; i++)
    {
      dot += a[i] * b[i];
      magA += a[i] * a[i];
      magB += b[i] * b[i];
    }

    if (magA <= 0f || magB <= 0f)
    {
      return 0f;
    }

    return dot / ((float)Math.Sqrt(magA) * (float)Math.Sqrt(magB));
  }

  private sealed class ChatResponseJson
  {
    public string? Answer { get; init; }
    public int[]? CitationChunkIds { get; init; }
    public int[]? WebSourceIndexes { get; init; }
  }
}
