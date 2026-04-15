using Core.Domain.Entities;

namespace Core.Infrastructure.Persistence.Projects;

public enum ProjectFailure
{
  None = 0,
  NotFound,
  Conflict,
  Validation,
  Forbidden
}

public enum ProjectLibraryFilter
{
  All = 0,
  NotesOnly,
  ExcludeNotes
}

public sealed record ProjectResult<T>(bool Success, ProjectFailure Failure, string Message, T? Data = default)
{
  public static ProjectResult<T> Ok(T data, string message = "OK") => new(true, ProjectFailure.None, message, data);
  public static ProjectResult<T> Fail(ProjectFailure failure, string message) => new(false, failure, message);
}

public sealed record CreateProjectModel(
  string Title,
  string? Description,
  ProjectIcons Icon,
  string? Color,
  DateTimeOffset Start,
  DateTimeOffset? End,
  IReadOnlyList<Guid>? LibraryIds);

public sealed record UpdateProjectModel(
  Guid ProjectId,
  string? Title,
  string? Description,
  ProjectIcons? Icon,
  string? Color,
  DateTimeOffset? Start,
  DateTimeOffset? End,
  IReadOnlyList<Guid>? LibraryIds,
  bool ReplaceLibraries = false);

public sealed record ProjectListQuery(string? Search, int Page, int PageSize);
public sealed record AvailableProjectLibrariesQuery(Guid? ProjectId, string? Search, ProjectLibraryFilter Filter, int Page, int PageSize);
public sealed record ProjectLibrariesQuery(Guid ProjectId, string? Search, ProjectLibraryFilter Filter, int Page, int PageSize);

public sealed record ProjectWithCounts(
  ProjectItem Project,
  int LibrariesCount,
  int NotesCount,
  IReadOnlyList<Guid> LibraryIds,
  double ProgressScore = 0,
  int ProgressLevel = 0,
  DateTimeOffset? ProgressCalculatedAtUtc = null);

public sealed record PaginatedProjectsResult(
  IReadOnlyList<ProjectWithCounts> Items,
  int TotalCount,
  int Page,
  int PageSize);

public sealed record AvailableProjectLibraryItem(
  Guid Id,
  string Title,
  LibraryItemType Type,
  Guid? ProjectId,
  DateTimeOffset UpdatedAtUtc);

public sealed record PaginatedAvailableLibrariesResult(
  IReadOnlyList<AvailableProjectLibraryItem> Items,
  int TotalCount,
  int Page,
  int PageSize);
