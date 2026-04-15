using Core.Infrastructure.Persistence.ExploreCatalog;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Categories.Admin;

public sealed class CreateCategoryEndpoint(ExploreCatalogService catalog) : Endpoint<CreateCategoryRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Post("/catalog/categories");
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(CreateCategoryRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await HttpContext.WriteCatalogFailureAsync(CatalogFailure.Forbidden, "Missing or invalid access token.", ct);
      return;
    }

    var result = await _catalog.CreateCategoryAsync(actor, new CreateCategoryModel(req.Name!, req.Description!), ct);
    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(CategoryDto.FromEntity(result.Data!), ct);
  }
}

public sealed class CreateCategoryRequest
{
  public string? Name { get; init; }
  public string? Description { get; init; }
}

public sealed class CreateCategoryValidator : Validator<CreateCategoryRequest>
{
  public CreateCategoryValidator()
  {
    RuleFor(x => x.Name).NotEmpty().MinimumLength(2).MaximumLength(100);
    RuleFor(x => x.Description).NotEmpty().MinimumLength(3).MaximumLength(500);
  }
}
