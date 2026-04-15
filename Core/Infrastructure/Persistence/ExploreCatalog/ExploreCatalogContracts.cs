using Core.Domain.Entities;

namespace Core.Infrastructure.Persistence.ExploreCatalog;

public enum CatalogFailure
{
  None = 0,
  NotFound,
  Conflict,
  Validation,
  Forbidden
}

public sealed record CatalogResult<T>(bool Success, CatalogFailure Failure, string Message, T? Data = default)
{
  public static CatalogResult<T> Ok(T data, string message = "OK") => new(true, CatalogFailure.None, message, data);
  public static CatalogResult<T> Fail(CatalogFailure failure, string message) => new(false, failure, message);
}

public sealed record PagedCatalogResult<T>(
  IReadOnlyList<T> Items,
  int TotalCount,
  int Page,
  int PageSize);

public sealed record CategoryListQuery(string? Search, int Page, int PageSize);
public sealed record ExploreListQuery(Guid? CategoryId, string? Search, int Page, int PageSize);

public sealed record CreateCategoryModel(string Name, string Description);
public sealed record UpdateCategoryModel(Guid CategoryId, string Name, string Description);

public sealed record CreateExploreModel(string Title, string Description, string Copyright, string Url, Guid CategoryId);
public sealed record UpdateExploreModel(Guid ExploreId, string Title, string Description, string Copyright, string Url, Guid CategoryId);
