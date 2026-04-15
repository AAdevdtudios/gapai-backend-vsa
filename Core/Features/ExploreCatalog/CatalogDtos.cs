using Core.Domain.Entities;
using Core.Infrastructure.Persistence.ExploreCatalog;

namespace Core.Features.ExploreCatalog;

public sealed class CategoryDto
{
  public required Guid Id { get; init; }
  public required string Name { get; init; }
  public required string Description { get; init; }
  public required DateTimeOffset CreatedAtUtc { get; init; }

  public static CategoryDto FromEntity(Category category) => new()
  {
    Id = category.Id,
    Name = category.Name,
    Description = category.Description,
    CreatedAtUtc = category.CreatedAtUtc
  };
}

public sealed class ExploreDto
{
  public required Guid Id { get; init; }
  public required string Title { get; init; }
  public required string Description { get; init; }
  public required string Copyright { get; init; }
  public required string Url { get; init; }
  public required Guid CategoryId { get; init; }
  public required int Downloads { get; init; }
  public required DateTimeOffset CreatedAtUtc { get; init; }
  public required DateTimeOffset UpdatedAtUtc { get; init; }

  public static ExploreDto FromEntity(Explore explore) => new()
  {
    Id = explore.Id,
    Title = explore.Title,
    Description = explore.Description,
    Copyright = explore.Copyright,
    Url = explore.Url,
    CategoryId = explore.CategoryId,
    Downloads = explore.Downloads,
    CreatedAtUtc = explore.CreatedAtUtc,
    UpdatedAtUtc = explore.UpdatedAtUtc
  };
}

public static class CatalogHttpExtensions
{
  public static Task WriteCatalogFailureAsync(this HttpContext context, CatalogFailure failure, string message, CancellationToken ct)
  {
    context.Response.StatusCode = failure switch
    {
      CatalogFailure.NotFound => StatusCodes.Status404NotFound,
      CatalogFailure.Conflict => StatusCodes.Status409Conflict,
      CatalogFailure.Validation => StatusCodes.Status400BadRequest,
      CatalogFailure.Forbidden => StatusCodes.Status403Forbidden,
      _ => StatusCodes.Status400BadRequest
    };

    return context.Response.WriteAsJsonAsync(new
    {
      error = message,
      code = failure.ToString()
    }, ct);
  }
}
