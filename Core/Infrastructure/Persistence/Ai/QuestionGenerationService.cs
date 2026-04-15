using System.Text.Json;
using System.Text.RegularExpressions;
using Core.Domain.Entities;
using Core.Infrastructure.Ai;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class QuestionGenerationService
{
  private const int MaxContentCharsForPrompt = 3500;
  private const int MaxAttempts = 3;

  private static readonly string[] DefaultEssayRubric =
  [
    "Accuracy of core concepts",
    "Depth of explanation",
    "Use of relevant examples"
  ];

  private readonly AppDbContext _db;
  private readonly IAiClient _aiClient;
  private readonly ILogger<QuestionGenerationService> _logger;

  public QuestionGenerationService(
    AppDbContext db,
    IAiClient aiClient,
    ILogger<QuestionGenerationService> logger)
  {
    _db = db;
    _aiClient = aiClient;
    _logger = logger;
  }

  public async Task<GenerateQuestionsResult> GenerateQuestionsAsync(
    CurrentUser actor,
    GenerateQuestionsRequest request,
    CancellationToken ct = default)
  {
    try
    {
      var normalizedType = request.QuestionType.Trim().ToLowerInvariant();
      var normalizedDifficulty = request.Difficulty.Trim().ToLowerInvariant();

      var validationResult = ValidateRequest(normalizedType, normalizedDifficulty, request.NumberOfQuestions);
      if (validationResult is not null)
      {
        return new GenerateQuestionsResult(false, validationResult);
      }

      var libraryItem = await _db.LibraryItems
        .AsNoTracking()
        .FirstOrDefaultAsync(x =>
          x.Id == request.LibraryItemId &&
          x.OwnerUserId == actor.UserId &&
          !x.IsDeleted, ct);

      if (libraryItem is null)
      {
        return new GenerateQuestionsResult(false, "Library item not found or access denied.");
      }

      // Never generate from a raw URL string; require extracted content unless an override is provided.
      if (string.IsNullOrWhiteSpace(request.SourceContentOverride) &&
          (libraryItem.LibraryItemType == LibraryItemType.Docs || libraryItem.LibraryItemType == LibraryItemType.Url) &&
          libraryItem.IngestionStatus != LibraryIngestionStatus.Ready)
      {
        return new GenerateQuestionsResult(false, $"Library content is not ready (status: {libraryItem.IngestionStatus}).");
      }

      var content = !string.IsNullOrWhiteSpace(request.SourceContentOverride)
        ? request.SourceContentOverride
        : BuildContentSource(libraryItem);
      if (string.IsNullOrWhiteSpace(content))
      {
        return new GenerateQuestionsResult(false, "Library item has no content. For Docs, wait for ingestion to complete.");
      }

      var normalizedRequest = request with { QuestionType = normalizedType, Difficulty = normalizedDifficulty };
      var distribution = BuildDistributionPlan(normalizedRequest);
      var generation = await GenerateByDistributionAsync(content, normalizedRequest, distribution, ct);
      if (!generation.Success || generation.Questions is null)
      {
        return new GenerateQuestionsResult(false, generation.Message);
      }

      return new GenerateQuestionsResult(true, "Questions generated successfully.", generation.Questions);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to generate questions for user {userId}", actor.UserId);
      return new GenerateQuestionsResult(false, "Failed to generate questions.");
    }
  }

  private static string? ValidateRequest(string normalizedType, string normalizedDifficulty, int count)
  {
    if (!AiQuestionTypes.Allowed.Contains(normalizedType))
      return "Invalid questionType. Allowed: multiple-choice, short-answer, essay, mixed.";

    if (!AiQuestionDifficulties.Allowed.Contains(normalizedDifficulty))
      return "Invalid difficulty. Allowed: easy, medium, hard, mixed.";

    if (count is not (5 or 10 or 15 or 20 or 25 or 30))
      return "numberOfQuestions must be one of 5, 10, 15, 20, 25, 30.";

    return null;
  }

  private static Dictionary<string, int> BuildDistributionPlan(GenerateQuestionsRequest request)
  {
    if (request.QuestionType != AiQuestionTypes.Mixed)
    {
      return new Dictionary<string, int> { [request.QuestionType] = request.NumberOfQuestions };
    }

    if (TryParseDistributionProfile(request.DistributionProfile, request.NumberOfQuestions, out var parsedProfile))
    {
      return parsedProfile;
    }

    // Exact mixed policy: 50% MCQ, 30% short-answer, 20% essay.
    var total = request.NumberOfQuestions;
    var mcq = (int)Math.Floor(total * 0.5);
    var shortAnswer = (int)Math.Floor(total * 0.3);
    var essay = total - mcq - shortAnswer;

    return new Dictionary<string, int>
    {
      [AiQuestionTypes.MultipleChoice] = mcq,
      [AiQuestionTypes.ShortAnswer] = shortAnswer,
      [AiQuestionTypes.Essay] = essay
    };
  }

  private static bool TryParseDistributionProfile(string? profile, int expectedTotal, out Dictionary<string, int> distribution)
  {
    distribution = new Dictionary<string, int>
    {
      [AiQuestionTypes.MultipleChoice] = 0,
      [AiQuestionTypes.ShortAnswer] = 0,
      [AiQuestionTypes.Essay] = 0
    };

    if (string.IsNullOrWhiteSpace(profile))
    {
      return false;
    }

    var parts = profile.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var part in parts)
    {
      var kv = part.Split('=', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
      if (kv.Length != 2 || !int.TryParse(kv[1], out var count) || count < 0)
      {
        return false;
      }

      var key = kv[0].Trim().ToLowerInvariant();
      var mapped = key switch
      {
        "multiple-choice" or "mcq" => AiQuestionTypes.MultipleChoice,
        "short-answer" or "short" => AiQuestionTypes.ShortAnswer,
        "essay" => AiQuestionTypes.Essay,
        _ => null
      };

      if (mapped is null)
      {
        return false;
      }

      distribution[mapped] = count;
    }

    var total = distribution.Values.Sum();
    return total == expectedTotal && distribution.Values.Any(v => v > 0);
  }

  private static string BuildDistributionText(IReadOnlyDictionary<string, int> distribution)
    => string.Join(", ", distribution.Select(x => $"{x.Key}:{x.Value}"));

  private static string BuildContentSource(LibraryItem item)
  {
    if (!string.IsNullOrWhiteSpace(item.Content))
      return item.Content;

    return string.Empty;
  }

  private static string BuildSystemPrompt(IReadOnlyDictionary<string, int> distribution)
    => "You generate study questions.\n" +
       "Return ONLY a valid JSON array. No markdown. No extra text.\n" +
       "Required schema per item:\n" +
       "{\n" +
       "  \"id\": \"1\",\n" +
       "  \"question\": \"...\",\n" +
       "  \"type\": \"multiple-choice|short-answer|essay\",\n" +
       "  \"options\": [\"...\"],\n" +
       "  \"answer\": \"...\",\n" +
       "  \"reason\": \"Why this is correct\",\n" +
       "  \"correctAnswers\": [\"...\"],\n" +
       "  \"rubric\": [\"...\"],\n" +
       "  \"difficulty\": \"easy|medium|hard\"\n" +
       "}\n" +
       "Hard policy:\n" +
       "- IDs must be sequential strings: \"1\",\"2\",...\n" +
       $"- Distribution must be EXACT: {BuildDistributionText(distribution)}\n" +
       "- multiple-choice: exactly 4 options, answer must match ONE option, correctAnswers length must be 1, reason required\n" +
       "- short-answer: options must be null/omitted, correctAnswers must contain at least one non-empty answer, reason required\n" +
       "- essay: options must be null/omitted, answer must be null/omitted, rubric must contain at least 2 criteria, reason required\n" +
       "- difficulty must be easy|medium|hard";

  private static string BuildUserPrompt(string content, GenerateQuestionsRequest request, IReadOnlyDictionary<string, int> distribution)
  {
    var sliced = content.Length > MaxContentCharsForPrompt ? content[..MaxContentCharsForPrompt] : content;

    return $"""
Generate exactly {request.NumberOfQuestions} questions.
questionType: {request.QuestionType}
difficulty: {request.Difficulty}
exactDistribution: {BuildDistributionText(distribution)}
focusArea: {request.FocusArea ?? ""}
additionalInstructions: {request.AdditionalInstructions ?? ""}
sourceLabel: {request.SourceLabel ?? "library-item"}

CONTENT:
{sliced}
""";
  }

  private static string BuildRepairPrompt(GenerateQuestionsRequest request, IReadOnlyDictionary<string, int> distribution, string previousOutput, string reason)
    => $"""
Your previous output violated contract: {reason}
Regenerate from scratch.
Required EXACT distribution: {BuildDistributionText(distribution)}
questionType: {request.QuestionType}
difficulty: {request.Difficulty}
Return ONLY valid JSON array.
Previous invalid output:
{previousOutput}
""";

  private static IReadOnlyList<GeneratedQuestion> ParseQuestionsJson(string jsonResponse)
  {
    foreach (var candidate in BuildJsonCandidates(jsonResponse))
    {
      if (TryDeserializeQuestions(candidate, out var parsed))
      {
        return parsed;
      }
    }

    throw new JsonException("Could not parse a valid questions JSON array.");
  }

  private static IEnumerable<string> BuildJsonCandidates(string input)
  {
    var trimmed = StripCodeFences(input).Trim();

    if (string.IsNullOrWhiteSpace(trimmed))
    {
      yield break;
    }

    yield return trimmed;

    var array = ExtractFirstJsonArray(trimmed);
    if (!string.IsNullOrWhiteSpace(array))
    {
      yield return array;
      yield return RemoveTrailingCommas(array);
    }

    var fromObject = ExtractQuestionsArrayFromObject(trimmed);
    if (!string.IsNullOrWhiteSpace(fromObject))
    {
      yield return fromObject;
      yield return RemoveTrailingCommas(fromObject);
    }

    var sanitized = RemoveTrailingCommas(trimmed);
    if (!string.Equals(sanitized, trimmed, StringComparison.Ordinal))
    {
      yield return sanitized;
      var sanitizedArray = ExtractFirstJsonArray(sanitized);
      if (!string.IsNullOrWhiteSpace(sanitizedArray))
      {
        yield return sanitizedArray;
      }
    }
  }

  private static bool TryDeserializeQuestions(string json, out IReadOnlyList<GeneratedQuestion> parsed)
  {
    parsed = Array.Empty<GeneratedQuestion>();
    try
    {
      var result = JsonSerializer.Deserialize<List<GeneratedQuestion>>(
        json,
        new JsonSerializerOptions
        {
          PropertyNameCaseInsensitive = true,
          AllowTrailingCommas = true,
          ReadCommentHandling = JsonCommentHandling.Skip
        });

      if (result is null)
      {
        return false;
      }

      parsed = result;
      return true;
    }
    catch
    {
      return false;
    }
  }

  private static string StripCodeFences(string input)
  {
    var trimmed = input.Trim();
    if (!trimmed.StartsWith("```", StringComparison.Ordinal))
    {
      return trimmed;
    }

    var withoutStart = Regex.Replace(trimmed, @"^```[a-zA-Z0-9_-]*\s*", string.Empty);
    var withoutEnd = Regex.Replace(withoutStart, @"\s*```$", string.Empty);
    return withoutEnd.Trim();
  }

  private static string RemoveTrailingCommas(string input)
    => Regex.Replace(input, @",\s*([}\]])", "$1");

  private static string? ExtractQuestionsArrayFromObject(string input)
  {
    try
    {
      using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { AllowTrailingCommas = true });
      if (doc.RootElement.ValueKind != JsonValueKind.Object)
      {
        return null;
      }

      if (doc.RootElement.TryGetProperty("questions", out var questions) && questions.ValueKind == JsonValueKind.Array)
      {
        return questions.GetRawText();
      }

      return null;
    }
    catch
    {
      return null;
    }
  }

  private static string? ExtractFirstJsonArray(string input)
  {
    var start = input.IndexOf('[');
    if (start < 0)
    {
      return null;
    }

    var inString = false;
    var escape = false;
    var depth = 0;

    for (var i = start; i < input.Length; i++)
    {
      var c = input[i];
      if (inString)
      {
        if (escape)
        {
          escape = false;
          continue;
        }

        if (c == '\\')
        {
          escape = true;
          continue;
        }

        if (c == '"')
        {
          inString = false;
        }

        continue;
      }

      if (c == '"')
      {
        inString = true;
        continue;
      }

      if (c == '[')
      {
        depth++;
      }
      else if (c == ']')
      {
        depth--;
        if (depth == 0)
        {
          return input[start..(i + 1)];
        }
      }
    }

    return null;
  }

  private static IReadOnlyList<GeneratedQuestion> NormalizeQuestions(IReadOnlyList<GeneratedQuestion> questions)
  {
    var normalized = new List<GeneratedQuestion>(questions.Count);

    for (var i = 0; i < questions.Count; i++)
    {
      var q = questions[i];
      var type = q.Type.Trim().ToLowerInvariant();
      var difficulty = q.Difficulty.Trim().ToLowerInvariant();
      var options = q.Options?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToArray();
      var answer = string.IsNullOrWhiteSpace(q.Answer) ? null : q.Answer.Trim();
      var reason = string.IsNullOrWhiteSpace(q.Reason) ? null : q.Reason.Trim();
      var correctAnswers = q.CorrectAnswers?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
      var rubric = q.Rubric?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToArray();

      if (type == AiQuestionTypes.MultipleChoice)
      {
        var mcqAnswer = answer;
        if (string.IsNullOrWhiteSpace(mcqAnswer) && correctAnswers is { Length: > 0 })
          mcqAnswer = correctAnswers[0];

        correctAnswers = string.IsNullOrWhiteSpace(mcqAnswer) ? correctAnswers : [mcqAnswer];
        if (string.IsNullOrWhiteSpace(reason) && !string.IsNullOrWhiteSpace(mcqAnswer))
          reason = $"Correct because {mcqAnswer} matches the concept from the source content.";
        rubric = null;
      }
      else if (type == AiQuestionTypes.ShortAnswer)
      {
        options = null;
        if (correctAnswers is null || correctAnswers.Length == 0)
        {
          if (!string.IsNullOrWhiteSpace(answer))
            correctAnswers = [answer];
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
          var basis = correctAnswers is { Length: > 0 } ? correctAnswers[0] : "the key concept";
          reason = $"Expected answer is based on {basis}.";
        }
        rubric = null;
      }
      else if (type == AiQuestionTypes.Essay)
      {
        options = null;
        answer = null;
        correctAnswers = null;
        if (rubric is null || rubric.Length < 2)
          rubric = DefaultEssayRubric;
        if (string.IsNullOrWhiteSpace(reason))
          reason = $"Essay is graded using rubric criteria: {string.Join(", ", rubric)}.";
      }

      normalized.Add(new GeneratedQuestion(
        (i + 1).ToString(),
        q.Question.Trim(),
        type,
        options,
        answer,
        difficulty,
        reason,
        correctAnswers,
        rubric));
    }

    return normalized;
  }

  private async Task<GenerateQuestionsResult> GenerateByDistributionAsync(
    string content,
    GenerateQuestionsRequest request,
    IReadOnlyDictionary<string, int> distribution,
    CancellationToken ct)
  {
    var collected = new List<GeneratedQuestion>();

    // Deterministic mixed generation: generate each type independently.
    // This prevents cross-type drift (e.g., expected 3 short-answer but got 2).
    foreach (var bucket in distribution.Where(x => x.Value > 0))
    {
      var typeRequest = request with
      {
        QuestionType = bucket.Key,
        NumberOfQuestions = bucket.Value
      };

      var generated = await GenerateSingleTypeAsync(content, typeRequest, ct);
      if (!generated.Success || generated.Questions is null)
      {
        return new GenerateQuestionsResult(false, generated.Message);
      }

      collected.AddRange(generated.Questions);
    }

    var renumbered = collected
      .Select((q, index) => q with { Id = (index + 1).ToString() })
      .ToList();

    var validationError = ValidateQuestionsAgainstRequest(renumbered, request, distribution);
    if (validationError is not null)
    {
      return new GenerateQuestionsResult(false, validationError);
    }

    return new GenerateQuestionsResult(true, "OK", renumbered);
  }

  private async Task<GenerateQuestionsResult> GenerateSingleTypeAsync(
    string content,
    GenerateQuestionsRequest request,
    CancellationToken ct)
  {
    var distribution = new Dictionary<string, int> { [request.QuestionType] = request.NumberOfQuestions };
    var systemPrompt = BuildSystemPrompt(distribution);
    string? lastError = null;
    var previousResponse = string.Empty;

    for (var attempt = 1; attempt <= MaxAttempts; attempt++)
    {
      var userPrompt = attempt == 1
        ? BuildUserPrompt(content, request, distribution)
        : BuildRepairPrompt(request, distribution, previousResponse, lastError ?? "Schema mismatch");

      var jsonResponse = await _aiClient.ChatJsonAsync(systemPrompt, userPrompt, ct);
      previousResponse = jsonResponse;

      IReadOnlyList<GeneratedQuestion> parsed;
      try
      {
        parsed = ParseQuestionsJson(jsonResponse);
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Question parse failed on attempt {attempt}", attempt);
        lastError = "Invalid JSON array returned.";
        continue;
      }

      var normalized = NormalizeQuestions(parsed);
      lastError = ValidateQuestionsAgainstRequest(normalized, request, distribution);
      if (lastError is null)
      {
        return new GenerateQuestionsResult(true, "OK", normalized);
      }

      _logger.LogWarning("Question generation contract violation on attempt {attempt}: {reason}", attempt, lastError);
    }

    var fallbackQuestions = BuildFallbackQuestions(content, request);
    if (fallbackQuestions.Count > 0)
    {
      _logger.LogWarning("Question generation fallback used after {attempts} attempts. Last error: {error}", MaxAttempts, lastError);
      return new GenerateQuestionsResult(true, "Generated with fallback formatter.", fallbackQuestions);
    }

    return new GenerateQuestionsResult(false, $"Failed to generate valid questions after {MaxAttempts} attempts. {lastError}");
  }

  private static IReadOnlyList<GeneratedQuestion> BuildFallbackQuestions(string content, GenerateQuestionsRequest request)
  {
    var points = ExtractKeyPoints(content, Math.Max(3, request.NumberOfQuestions));
    var difficulty = ResolveFallbackDifficulty(request.Difficulty);
    var output = new List<GeneratedQuestion>(request.NumberOfQuestions);

    for (var i = 0; i < request.NumberOfQuestions; i++)
    {
      var id = (i + 1).ToString();
      var point = points[i % points.Count];

      if (request.QuestionType == AiQuestionTypes.MultipleChoice)
      {
        var options = new[]
        {
          point,
          $"Not {point}",
          $"Alternative view of {point}",
          $"Unrelated to {point}"
        };

        output.Add(new GeneratedQuestion(
          id,
          $"Which option best matches this concept: {point}?",
          AiQuestionTypes.MultipleChoice,
          options,
          options[0],
          difficulty,
          $"The first option directly reflects the source concept: {point}.",
          [options[0]],
          null));
      }
      else if (request.QuestionType == AiQuestionTypes.ShortAnswer)
      {
        output.Add(new GeneratedQuestion(
          id,
          $"In one sentence, explain: {point}",
          AiQuestionTypes.ShortAnswer,
          null,
          point,
          difficulty,
          $"Expected answer should mention the key idea: {point}.",
          [point],
          null));
      }
      else // essay
      {
        output.Add(new GeneratedQuestion(
          id,
          $"Discuss this topic in depth and provide examples: {point}",
          AiQuestionTypes.Essay,
          null,
          null,
          difficulty,
          "Essay is evaluated using rubric quality criteria.",
          null,
          DefaultEssayRubric));
      }
    }

    return output;
  }

  private static List<string> ExtractKeyPoints(string content, int targetCount)
  {
    var raw = content
      .Split(['.', '!', '?', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Where(x => x.Length >= 12)
      .Take(targetCount * 2)
      .Select(x => x.Length > 120 ? x[..120] : x)
      .Distinct()
      .ToList();

    if (raw.Count == 0)
    {
      raw.Add("core concept");
      raw.Add("key principle");
      raw.Add("practical application");
    }

    return raw.Take(Math.Max(1, targetCount)).ToList();
  }

  private static string ResolveFallbackDifficulty(string requested)
    => requested == AiQuestionDifficulties.Mixed ? AiQuestionDifficulties.Medium : requested;

  private static string? ValidateQuestionsAgainstRequest(
    IReadOnlyList<GeneratedQuestion> questions,
    GenerateQuestionsRequest request,
    IReadOnlyDictionary<string, int> distribution)
  {
    if (questions.Count != request.NumberOfQuestions)
      return $"Expected {request.NumberOfQuestions} questions but got {questions.Count}.";

    var counter = new Dictionary<string, int>
    {
      [AiQuestionTypes.MultipleChoice] = 0,
      [AiQuestionTypes.ShortAnswer] = 0,
      [AiQuestionTypes.Essay] = 0
    };

    for (var i = 0; i < questions.Count; i++)
    {
      var q = questions[i];
      var expectedId = (i + 1).ToString();

      if (q.Id != expectedId)
        return $"Question IDs must be sequential string values. Expected id {expectedId}.";

      if (string.IsNullOrWhiteSpace(q.Question))
        return $"Question {q.Id} text is required.";
      if (string.IsNullOrWhiteSpace(q.Reason))
        return $"Question {q.Id} reason is required.";

      var type = q.Type.Trim().ToLowerInvariant();
      var difficulty = q.Difficulty.Trim().ToLowerInvariant();

      if (type is not (AiQuestionTypes.MultipleChoice or AiQuestionTypes.ShortAnswer or AiQuestionTypes.Essay))
        return $"Invalid question type at id {q.Id}.";

      counter[type]++;

      if (difficulty is not (AiQuestionDifficulties.Easy or AiQuestionDifficulties.Medium or AiQuestionDifficulties.Hard))
        return $"Invalid difficulty at id {q.Id}.";

      if (request.QuestionType != AiQuestionTypes.Mixed && type != request.QuestionType)
        return $"Question {q.Id} type mismatch. Expected {request.QuestionType}, got {type}.";

      if (request.Difficulty != AiQuestionDifficulties.Mixed && difficulty != request.Difficulty)
        return $"Question {q.Id} difficulty mismatch. Expected {request.Difficulty}, got {difficulty}.";

      if (type == AiQuestionTypes.MultipleChoice)
      {
        if (q.Options is null || q.Options.Length != 4 || q.Options.Any(string.IsNullOrWhiteSpace))
          return $"Multiple-choice question {q.Id} must contain exactly 4 non-empty options.";

        if (q.CorrectAnswers is null || q.CorrectAnswers.Length != 1)
          return $"Multiple-choice question {q.Id} must have exactly one correct answer in correctAnswers.";

        if (!q.Options.Contains(q.CorrectAnswers[0]))
          return $"Multiple-choice question {q.Id} correct answer must match one option.";

        if (string.IsNullOrWhiteSpace(q.Answer) || !q.Answer.Equals(q.CorrectAnswers[0], StringComparison.OrdinalIgnoreCase))
          return $"Multiple-choice question {q.Id} answer must match correctAnswers[0].";
      }

      if (type == AiQuestionTypes.ShortAnswer)
      {
        if (q.Options is { Length: > 0 })
          return $"Short-answer question {q.Id} must not include options.";

        if (q.CorrectAnswers is null || q.CorrectAnswers.Length == 0)
          return $"Short-answer question {q.Id} must include at least one correct answer.";
      }

      if (type == AiQuestionTypes.Essay)
      {
        if (q.Options is { Length: > 0 })
          return $"Essay question {q.Id} must not include options.";

        if (!string.IsNullOrWhiteSpace(q.Answer) || q.CorrectAnswers is { Length: > 0 })
          return $"Essay question {q.Id} must not include direct answer fields.";

        if (q.Rubric is null || q.Rubric.Length < 2)
          return $"Essay question {q.Id} must include rubric with at least 2 criteria.";
      }
    }

    foreach (var kvp in distribution)
    {
      if (!counter.TryGetValue(kvp.Key, out var actual) || actual != kvp.Value)
        return $"Mixed distribution mismatch for {kvp.Key}. Expected {kvp.Value}, got {actual}.";
    }

    return null;
  }
}
