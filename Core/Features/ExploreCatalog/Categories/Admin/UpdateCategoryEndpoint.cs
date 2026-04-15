using Core.Infrastructure.Persistence.ExploreCatalog;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Categories.Admin;

public sealed class UpdateCategoryEndpoint(ExploreCatalogService catalog) : Endpoint<UpdateCategoryRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Put("/catalog/categories/{categoryId:guid}");
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(UpdateCategoryRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await HttpContext.WriteCatalogFailureAsync(CatalogFailure.Forbidden, "Missing or invalid access token.", ct);
      return;
    }

    var result = await _catalog.UpdateCategoryAsync(actor, new UpdateCategoryModel(req.CategoryId!.Value, req.Name!, req.Description!), ct);
    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(CategoryDto.FromEntity(result.Data!), ct);
  }
}

public sealed class UpdateCategoryRequest
{
  public Guid? CategoryId { get; init; }
  public string? Name { get; init; }
  public string? Description { get; init; }
}

public sealed class UpdateCategoryValidator : Validator<UpdateCategoryRequest>
{
  public UpdateCategoryValidator()
  {
    RuleFor(x => x.Name).NotEmpty().MinimumLength(2).MaximumLength(100);
    RuleFor(x => x.Description).NotEmpty().MinimumLength(3).MaximumLength(500);
    RuleFor(x => x.CategoryId).NotEmpty();
  }
}
