using Core.Infrastructure.Persistence.ExploreCatalog;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Explores.Admin;

public sealed class DeleteExploreEndpoint(ExploreCatalogService catalog) : Endpoint<DeleteExploreRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Delete("/catalog/explores/{exploreId:guid}");
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(DeleteExploreRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await HttpContext.WriteCatalogFailureAsync(CatalogFailure.Forbidden, "Missing or invalid access token.", ct);
      return;
    }

    var result = await _catalog.DeleteExploreAsync(actor, req.ExploreId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(new { message = result.Message }, ct);
  }
}

public sealed class DeleteExploreRequest
{
  public required Guid ExploreId { get; init; }
}
