using Core.Infrastructure.Persistence.ExploreCatalog;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Categories.Read;

public sealed class GetCategoryByIdEndpoint(ExploreCatalogService catalog) : Endpoint<GetCategoryByIdRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Get("/catalog/categories/{categoryId:guid}");
    AllowAnonymous();
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(GetCategoryByIdRequest req, CancellationToken ct)
  {
    var result = await _catalog.GetCategoryByIdAsync(req.CategoryId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(CategoryDto.FromEntity(result.Data!), ct);
  }
}

public sealed class GetCategoryByIdRequest
{
  public required Guid CategoryId { get; init; }
}
