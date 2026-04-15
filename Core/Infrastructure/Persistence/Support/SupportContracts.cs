using Core.Domain.Entities;

namespace Core.Infrastructure.Persistence.Support;

public static class SupportCategories
{
  public const string All = "all";
  public const string Library = "library";
  public const string AiChat = "ai-chat";
  public const string Questions = "questions";
  public const string Projects = "projects";
  public const string Timetable = "timetable";
  public const string Account = "account";
  public const string General = "general";

  public static readonly HashSet<string> Allowed =
  [
    All,
    Library,
    AiChat,
    Questions,
    Projects,
    Timetable,
    Account,
    General
  ];

  public static readonly IReadOnlyList<string> Ordered =
  [
    All,
    Library,
    AiChat,
    Questions,
    Projects,
    Timetable,
    Account,
    General
  ];
}

public sealed record SupportArticleDto(
  Guid Id,
  string Category,
  string Question,
  string Answer,
  int SortOrder,
  DateTimeOffset UpdatedAtUtc);

public sealed record SupportListResult(
  IReadOnlyList<string> Categories,
  IReadOnlyList<SupportArticleDto> Items);
