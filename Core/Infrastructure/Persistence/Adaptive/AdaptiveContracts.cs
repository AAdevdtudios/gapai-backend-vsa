using Core.Infrastructure.Persistence.Ai;

namespace Core.Infrastructure.Persistence.Adaptive;

public sealed record AdaptiveProgressResult(
  string ModelVersion,
  double ProgressScore,
  int ProgressLevel,
  double ActivityComponent,
  double MasteryComponent,
  int ContributingSignalsCount,
  DateTimeOffset CalculatedAtUtc);

public sealed record AdaptiveQuestionRequest(
  int NumberOfQuestions,
  string? FocusArea,
  string? AdditionalInstructions,
  string? SourceMode = null,
  Guid? LibraryItemId = null
);

public sealed record AdaptiveQuestionSubmissionResponse(
  Guid ProjectId,
  Guid JobId,
  string Status,
  string SourceMode,
  int SourceLibraryCount,
  IReadOnlyList<Guid> SourceLibraryIds,
  string InferredDifficulty,
  int ComplexityLevel,
  string DistributionProfile,
  double ProgressScore,
  int ProgressLevel,
  string ModelVersion
);

public sealed record AdaptiveChatRequest(
  Guid? LibraryItemId,
  Guid? SessionId,
  string Message,
  string? AiTier = null,
  bool IncludeWeb = true
);

public sealed record AdaptiveChatResponse(
  Guid ProjectId,
  Guid LibraryItemId,
  ChatResponse Chat,
  string AiTier,
  double ProgressScore,
  int ProgressLevel,
  string ModelVersion
);

public sealed record AdaptiveChatProviderItem(
  string Tier,
  string Provider,
  string Model,
  bool IsDefault
);

public sealed record AdaptiveChatProvidersResponse(
  Guid ProjectId,
  IReadOnlyList<AdaptiveChatProviderItem> Items
);

public sealed record AdaptiveChatSessionItem(
  Guid SessionId,
  Guid LibraryItemId,
  string LibraryTitle,
  string Title,
  DateTimeOffset UpdatedAtUtc,
  DateTimeOffset CreatedAtUtc
);

public sealed record AdaptiveChatSessionsResponse(
  Guid ProjectId,
  int Count,
  IReadOnlyList<AdaptiveChatSessionItem> Items
);

public sealed record AdaptiveChatMessageItem(
  Guid MessageId,
  string Role,
  string Content,
  DateTimeOffset CreatedAtUtc
);

public sealed record AdaptiveChatMessagesResponse(
  Guid ProjectId,
  Guid SessionId,
  int Count,
  IReadOnlyList<AdaptiveChatMessageItem> Items
);

public sealed record AdaptiveDeleteChatSessionResponse(
  Guid ProjectId,
  Guid SessionId,
  bool Deleted
);

public sealed record AdaptiveChatLibraryItem(
  Guid LibraryItemId,
  string Title,
  string Type,
  string IngestionStatus,
  DateTimeOffset UpdatedAtUtc
);

public sealed record AdaptiveChatLibrariesResponse(
  Guid ProjectId,
  int Count,
  IReadOnlyList<AdaptiveChatLibraryItem> Items
);

public sealed record AdaptiveQuestionAttemptInput(
  GeneratedQuestion Question,
  string UserAnswer
);

public sealed record AdaptiveEvaluateQuestionsRequest(
  Guid ProjectId,
  Guid? LibraryItemId,
  IReadOnlyList<AdaptiveQuestionAttemptInput> Attempts,
  Guid? JobId = null
);

public sealed record AdaptiveQuestionEvaluationItem(
  string QuestionId,
  string QuestionType,
  string Difficulty,
  string UserAnswer,
  bool Correct,
  int Score,
  string Feedback
);

public sealed record AdaptiveQuestionEvaluationResponse(
  Guid ProjectId,
  Guid? LibraryItemId,
  int TotalQuestions,
  int CorrectCount,
  double AverageScore,
  IReadOnlyList<AdaptiveQuestionEvaluationItem> Results,
  AdaptiveProgressResult Progress
);

public sealed record AdaptiveProgressReportResponse(
  Guid ProjectId,
  AdaptiveProgressResult Current,
  int AttemptsInLast30Days,
  double AverageScoreInLast30Days,
  int CorrectAnswersInLast30Days,
  int TotalAnswersInLast30Days,
  IReadOnlyList<AdaptiveProgressResult> RecentSnapshots
);
