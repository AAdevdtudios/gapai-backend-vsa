using Core.Infrastructure.Persistence.ExploreCatalog;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Explores.Read;

public sealed class ListExploresEndpoint(ExploreCatalogService catalog) : Endpoint<ListExploresRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Get("/catalog/explores");
    AllowAnonymous();
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(ListExploresRequest req, CancellationToken ct)
  {
    var result = await _catalog.ListExploresAsync(new ExploreListQuery(req.CategoryId, req.Search, req.Page, req.PageSize), ct);
    var items = result.Items
      .Select(ExploreDto.FromEntity)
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

public sealed class ListExploresRequest
{
  public Guid? CategoryId { get; init; }
  public string? Search { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}
