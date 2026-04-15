using Core.Infrastructure.Persistence.ExploreCatalog;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Categories.Read;

public sealed class ListCategoriesEndpoint(ExploreCatalogService catalog) : Endpoint<ListCategoriesRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Get("/catalog/categories");
    AllowAnonymous();
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(ListCategoriesRequest req, CancellationToken ct)
  {
    var result = await _catalog.ListCategoriesAsync(new CategoryListQuery(req.Search, req.Page, req.PageSize), ct);
    var items = result.Items
      .Select(CategoryDto.FromEntity)
      .ToList();

    await HttpContext.Response.WriteAsJsonAsync(new
    {
      count = items.Count,
      totalCount = result.TotalCount,
      page = result.Page,
      pageSize = result.PageSize,
      items
    }, ct);
  }
}

public sealed class ListCategoriesRequest
{
  public string? Search { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}
