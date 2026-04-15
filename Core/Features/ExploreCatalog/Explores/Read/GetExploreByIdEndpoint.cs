using Core.Infrastructure.Persistence.ExploreCatalog;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Explores.Read;

public sealed class GetExploreByIdEndpoint(ExploreCatalogService catalog) : Endpoint<GetExploreByIdRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Get("/catalog/explores/{exploreId:guid}");
    AllowAnonymous();
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(GetExploreByIdRequest req, CancellationToken ct)
  {
    var result = await _catalog.GetExploreByIdAsync(req.ExploreId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(ExploreDto.FromEntity(result.Data!), ct);
  }
}

public sealed class GetExploreByIdRequest
{
  public required Guid ExploreId { get; init; }
}
