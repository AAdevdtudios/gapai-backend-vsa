using System.Text.Json;
using System.Net.Http.Json;
using Core.Infrastructure.Ai;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class AnswerVerificationService(
  IAiClient aiClient,
  IHttpClientFactory httpClientFactory,
  AiOptions aiOptions,
  ILogger<AnswerVerificationService> logger)
{
  private readonly IAiClient _aiClient = aiClient;
  private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
  private readonly AiOptions _aiOptions = aiOptions;
  private readonly ILogger<AnswerVerificationService> _logger = logger;

  public async Task<VerifyAnswerResponse> VerifyAsync(VerifyAnswerRequest req, CancellationToken ct = default)
  {
    var type = req.Question.Type.Trim().ToLowerInvariant();

    return type switch
    {
      AiQuestionTypes.MultipleChoice => VerifyMcq(req),
      AiQuestionTypes.ShortAnswer => VerifyShort(req),
      AiQuestionTypes.Essay => await VerifyEssayAsync(req, ct),
      _ => new VerifyAnswerResponse(false, 0, "Unsupported question type")
    };
  }

  public async Task<Dictionary<string, double>> EstimateDifficultyToleranceMapAsync(
    IReadOnlyList<GeneratedQuestion> questions,
    CancellationToken ct = default)
  {
    var fallback = questions.ToDictionary(
      q => q.Id,
      q => LabelToTolerance(q.Difficulty));

    if (questions.Count == 0)
    {
      return fallback;
    }

    if (!_aiOptions.Provider.Equals("ollama", StringComparison.OrdinalIgnoreCase))
    {
      return fallback;
    }

    try
    {
      var payload = questions.Select(q => new
      {
        id = q.Id,
        type = q.Type,
        question = q.Question,
        difficulty = q.Difficulty
      }).ToArray();

      var systemPrompt = "Classify each question difficulty. Return ONLY JSON array: [{\"id\":\"...\",\"difficulty\":\"easy|medium|hard\"}].";
      var userPrompt = $"Questions: {JsonSerializer.Serialize(payload)}";

      var client = _httpClientFactory.CreateClient();
      client.BaseAddress = new Uri(_aiOptions.OllamaBaseUrl);
      client.Timeout = TimeSpan.FromSeconds(Math.Max(10, _aiOptions.RequestTimeoutSeconds));

      var req = new
      {
        model = _aiOptions.OllamaLightModel,
        stream = false,
        options = new
        {
          temperature = 0.1,
          num_predict = 300
        },
        messages = new[]
        {
          new { role = "system", content = systemPrompt },
          new { role = "user", content = userPrompt }
        }
      };

      using var resp = await client.PostAsJsonAsync("/api/chat", req, ct);
      resp.EnsureSuccessStatusCode();
      var body = await resp.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken: ct);
      var raw = body?.Message?.Content?.Trim() ?? string.Empty;

      var parsed = ParseDifficultyArray(raw);
      foreach (var item in parsed)
      {
        if (!string.IsNullOrWhiteSpace(item.Id))
        {
          fallback[item.Id] = LabelToTolerance(item.Difficulty);
        }
      }

      return fallback;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Difficulty estimation fallback used");
      return fallback;
    }
  }

  private static VerifyAnswerResponse VerifyMcq(VerifyAnswerRequest req)
  {
    var accepted = req.Question.CorrectAnswers ??
                   (string.IsNullOrWhiteSpace(req.Question.Answer) ? Array.Empty<string>() : [req.Question.Answer]);

    var correct = accepted.Any(a => a.Equals(req.UserAnswer.Trim(), StringComparison.OrdinalIgnoreCase));
    return correct
      ? new VerifyAnswerResponse(true, 100, "Correct answer")
      : new VerifyAnswerResponse(false, 0, "Incorrect answer");
  }

  private static VerifyAnswerResponse VerifyShort(VerifyAnswerRequest req)
  {
    var expected = req.Question.CorrectAnswers ??
                   (string.IsNullOrWhiteSpace(req.Question.Answer) ? Array.Empty<string>() : [req.Question.Answer]);

    var user = req.UserAnswer.Trim();
    var exact = expected.Any(a => a.Equals(user, StringComparison.OrdinalIgnoreCase) || AreEquivalentShortAnswer(user, a));
    if (exact)
      return new VerifyAnswerResponse(true, 100, "Correct answer");

    var bestSimilarity = expected
      .Select(a => Similarity(user, a))
      .DefaultIfEmpty(0)
      .Max();

    var score = (int)Math.Round(bestSimilarity * 100);
    var correct = score >= 70;
    return new VerifyAnswerResponse(correct, score, correct ? "Acceptable answer" : "Answer does not match expected response");
  }

  private async Task<VerifyAnswerResponse> VerifyEssayAsync(VerifyAnswerRequest req, CancellationToken ct)
  {
    try
    {
      var rubric = req.Question.Rubric is { Length: > 0 }
        ? string.Join("; ", req.Question.Rubric)
        : "Accuracy;Depth;Clarity";

      var systemPrompt =
        "You evaluate student essay answers. Return ONLY JSON {\"score\":0-100,\"feedback\":\"...\"}. No markdown.";

      var userPrompt = $"""
Question: {req.Question.Question}
Rubric: {rubric}
StudentAnswer: {req.UserAnswer}
""";

      var json = await _aiClient.ChatJsonAsync(systemPrompt, userPrompt, ct);
      var parsed = ParseEssayVerification(json);
      var correct = parsed.Score >= 60;
      return new VerifyAnswerResponse(correct, parsed.Score, parsed.Feedback);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Essay verification fallback triggered");
      return new VerifyAnswerResponse(false, 0, "Could not evaluate essay answer.");
    }
  }

  private static (int Score, string Feedback) ParseEssayVerification(string input)
  {
    var trimmed = input.Trim();
    if (!trimmed.StartsWith('{'))
    {
      var start = trimmed.IndexOf('{');
      var end = trimmed.LastIndexOf('}');
      if (start >= 0 && end > start)
      {
        trimmed = trimmed[start..(end + 1)];
      }
    }

    var model = JsonSerializer.Deserialize<EssayVerifyJson>(trimmed, new JsonSerializerOptions
    {
      PropertyNameCaseInsensitive = true
    });

    var score = Math.Clamp(model?.Score ?? 0, 0, 100);
    var feedback = string.IsNullOrWhiteSpace(model?.Feedback) ? "No feedback provided" : model!.Feedback;
    return (score, feedback);
  }

  private static double Similarity(string a, string b)
  {
    var aa = Normalize(a);
    var bb = Normalize(b);
    if (aa.Count == 0 || bb.Count == 0)
      return 0;

    var inter = aa.Intersect(bb).Count();
    return (2d * inter) / (aa.Count + bb.Count);
  }

  private static List<string> Normalize(string value)
    => value.ToLowerInvariant()
      .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(s => s.Trim('.', ',', ';', ':', '?', '!'))
      .Where(s => s.Length > 0)
      .ToList();

  private static bool AreEquivalentShortAnswer(string user, string expected)
  {
    var left = CanonicalizeShortAnswer(user);
    var right = CanonicalizeShortAnswer(expected);
    return !string.IsNullOrWhiteSpace(left) && left.Equals(right, StringComparison.OrdinalIgnoreCase);
  }

  private static string CanonicalizeShortAnswer(string value)
  {
    // Normalize common formatting variance:
    // "14.4 %" == "14.4%", " 14.4% " == "14.4%"
    var compact = value.Trim().ToLowerInvariant();
    compact = compact.Replace(" %", "%").Replace("% ", "%");
    compact = string.Concat(compact.Where(c => !char.IsWhiteSpace(c)));
    return compact;
  }

  private sealed class EssayVerifyJson
  {
    public int Score { get; set; }
    public string? Feedback { get; set; }
  }

  private static IReadOnlyList<DifficultyJson> ParseDifficultyArray(string input)
  {
    var json = input.Trim();
    if (!json.StartsWith('['))
    {
      var start = json.IndexOf('[');
      var end = json.LastIndexOf(']');
      if (start >= 0 && end > start)
      {
        json = json[start..(end + 1)];
      }
    }

    return JsonSerializer.Deserialize<List<DifficultyJson>>(json, new JsonSerializerOptions
    {
      PropertyNameCaseInsensitive = true
    }) ?? [];
  }

  private static double LabelToTolerance(string? label)
  {
    return label?.Trim().ToLowerInvariant() switch
    {
      "easy" => 0.35,
      "medium" => 0.65,
      "hard" => 0.9,
      _ => 0.5
    };
  }

  private sealed class DifficultyJson
  {
    public string Id { get; set; } = string.Empty;
    public string Difficulty { get; set; } = "medium";
  }

  private sealed class OllamaChatResponse
  {
    public OllamaMessage? Message { get; set; }
  }

  private sealed class OllamaMessage
  {
    public string? Content { get; set; }
  }
}
