using Core.Domain.Entities;

namespace Core.Infrastructure.Persistence.UsersLibrary;

public enum LibraryFailure
{
  None = 0,
  NotFound,
  Conflict,
  Validation,
  Forbidden
}

public sealed record LibraryResult<T>(bool Success, LibraryFailure Failure, string Message, T? Data = default)
{
  public static LibraryResult<T> Ok(T data, string message = "OK") => new(true, LibraryFailure.None, message, data);
  public static LibraryResult<T> Fail(LibraryFailure failure, string message) => new(false, failure, message);
}

public sealed record CreateLibraryModel(string Title, LibraryItemType Type, string? Content, string? Url, string? DocsUrl, IFormFile? File);
public sealed record UpdateLibraryModel(Guid LibraryId, string? Title, LibraryItemType? Type, string? Content, string? Url, string? DocsUrl, IFormFile? File);

public sealed record LibraryListQuery(string? Search, LibraryItemType? Type, int Page, int PageSize);
