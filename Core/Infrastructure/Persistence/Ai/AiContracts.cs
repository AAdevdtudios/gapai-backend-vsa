namespace Core.Infrastructure.Persistence.Ai;

public static class AiQuestionTypes
{
  public const string MultipleChoice = "multiple-choice";
  public const string ShortAnswer = "short-answer";
  public const string Essay = "essay";
  public const string Mixed = "mixed";

  public static readonly HashSet<string> Allowed =
  [
    MultipleChoice,
    ShortAnswer,
    Essay,
    Mixed
  ];
}

public static class AiQuestionDifficulties
{
  public const string Easy = "easy";
  public const string Medium = "medium";
  public const string Hard = "hard";
  public const string Mixed = "mixed";

  public static readonly HashSet<string> Allowed =
  [
    Easy,
    Medium,
    Hard,
    Mixed
  ];
}

public sealed record GenerateQuestionsRequest(
  Guid LibraryItemId,
  string QuestionType,
  string Difficulty,
  int NumberOfQuestions,
  string? FocusArea,
  string? AdditionalInstructions,
  string? DistributionProfile = null,
  string? SourceContentOverride = null,
  string? SourceLabel = null
);

public sealed record GeneratedQuestion(
  string Id,
  string Question,
  string Type,
  string[]? Options,
  string? Answer,
  string Difficulty,
  string? Reason = null,
  string[]? CorrectAnswers = null,
  string[]? Rubric = null
);

public sealed record GenerateQuestionsResult(
  bool Success,
  string Message,
  IReadOnlyList<GeneratedQuestion>? Questions = null
);

public sealed record VerifyAnswerRequest(
  GeneratedQuestion Question,
  string UserAnswer,
  Guid? ProjectId = null,
  Guid? LibraryItemId = null
);

public sealed record VerifyAnswerResponse(
  bool Correct,
  int Score,
  string Feedback
);
