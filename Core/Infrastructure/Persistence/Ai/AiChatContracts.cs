namespace Core.Infrastructure.Persistence.Ai;

public sealed record ChatRequest(
  Guid LibraryItemId,
  Guid? SessionId,
  string Message,
  string? AiTier = null,
  bool IncludeWeb = true
);

public sealed record ChunkCitation(
  Guid ChunkId,
  string Snippet
);

public sealed record WebCitation(
  Guid SourceId,
  string Url,
  string Title,
  string Snippet
);

public sealed record ChatToolUsage(
  string Name,
  string Status,
  string Detail
);

public sealed record ChatResponse(
  Guid SessionId,
  string Answer,
  IReadOnlyList<ChunkCitation> Citations,
  string? AiTier = null,
  IReadOnlyList<WebCitation>? Sources = null,
  IReadOnlyList<ChatToolUsage>? ToolsUsed = null
);

public static class StudyStyles
{
  public const string Distributed = "distributed";
  public const string Cram = "cram";
  public const string Balanced = "balanced";

  public static readonly HashSet<string> Allowed =
  [
    Distributed,
    Cram,
    Balanced
  ];
}

public sealed record SubjectInfo(
  string Name,
  string Priority
);

public sealed record UnavailableSlot(
  string Day,
  string Start,
  string End
);

public sealed record DeadlineInfo(
  string Type,
  string Subject,
  string Date
);

public sealed record GenerateTimetableRequest(
  IReadOnlyList<SubjectInfo> Subjects,
  int StudyHoursPerDay,
  int BreakMinutes,
  string StudyStyle,
  IReadOnlyList<UnavailableSlot> UnavailableSlots,
  IReadOnlyList<DeadlineInfo> Deadlines,
  string StartDate,
  string EndDate
);

public sealed record StudyBlock(
  string? Subject,
  string Start,
  string End,
  string Type
);

public sealed record ScheduleDay(
  string Date,
  string Day,
  IReadOnlyList<StudyBlock> Blocks
);

public sealed record TimetableResponse(
  IReadOnlyList<ScheduleDay> Schedule,
  string Notes,
  TimetableValidationReport? Validation = null
);

public sealed record TimetableValidationReport(
  bool IsValid,
  int DaysValidated,
  int FailedRules,
  decimal AllocationDeviationPercent,
  int RepairAttempts
);
