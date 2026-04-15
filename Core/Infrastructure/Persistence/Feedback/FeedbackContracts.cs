using Core.Domain.Entities;

namespace Core.Infrastructure.Persistence.Feedback;

public static class FeedbackCategories
{
  public const string BugReport = "bug-report";
  public const string FeatureRequest = "feature-request";
  public const string Improvement = "improvement";
  public const string Praise = "praise";

  public static readonly HashSet<string> Allowed =
  [
    BugReport,
    FeatureRequest,
    Improvement,
    Praise
  ];
}

public static class FeedbackStatuses
{
  public const string Open = "open";
  public const string InReview = "in-review";
  public const string Resolved = "resolved";

  public static readonly HashSet<string> Allowed =
  [
    Open,
    InReview,
    Resolved
  ];
}

public sealed record FeedbackResult<T>(bool Success, string Message, T? Data = default)
{
  public static FeedbackResult<T> Ok(T data, string message = "OK") => new(true, message, data);
  public static FeedbackResult<T> Fail(string message) => new(false, message, default);
}

public sealed record FeedbackListQuery(string? Category, string? Status, int Page, int PageSize);

public sealed record CreateFeedbackModel(string Category, string Title, string Description, int OverallExperienceRating);

public sealed record UpdateFeedbackStatusModel(Guid FeedbackId, string Status, string? AdminResolution);

public sealed record FeedbackView(
  Guid Id,
  string Category,
  string Title,
  string Description,
  int OverallExperienceRating,
  string Status,
  string AdminResolution,
  int VoteCount,
  bool HasVoted,
  bool IsOwner,
  DateTimeOffset CreatedAtUtc,
  DateTimeOffset UpdatedAtUtc);

public sealed record PagedFeedbackResult(IReadOnlyList<FeedbackView> Items, int TotalCount, int Page, int PageSize);
