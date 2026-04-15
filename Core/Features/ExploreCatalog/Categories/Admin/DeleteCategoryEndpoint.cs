using Core.Infrastructure.Persistence.ExploreCatalog;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Categories.Admin;

public sealed class DeleteCategoryEndpoint(ExploreCatalogService catalog) : Endpoint<DeleteCategoryRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Delete("/catalog/categories/{categoryId:guid}");
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(DeleteCategoryRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await HttpContext.WriteCatalogFailureAsync(CatalogFailure.Forbidden, "Missing or invalid access token.", ct);
      return;
    }

    var result = await _catalog.DeleteCategoryAsync(actor, req.CategoryId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(new { message = result.Message }, ct);
  }
}

public sealed class DeleteCategoryRequest
{
  public required Guid CategoryId { get; init; }
}
