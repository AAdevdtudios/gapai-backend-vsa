using Core.Infrastructure.Persistence.ExploreCatalog;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.ExploreCatalog.Explores.Admin;

public sealed class CreateExploreEndpoint(ExploreCatalogService catalog) : Endpoint<CreateExploreRequest>
{
  private readonly ExploreCatalogService _catalog = catalog;

  public override void Configure()
  {
    Post("/catalog/explores");
    Tags("ExploreCatalog");
  }

  public override async Task HandleAsync(CreateExploreRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await HttpContext.WriteCatalogFailureAsync(CatalogFailure.Forbidden, "Missing or invalid access token.", ct);
      return;
    }

    var result = await _catalog.CreateExploreAsync(actor, new CreateExploreModel(
      req.Title!, req.Description!, req.Copyright!, req.Url!, req.CategoryId!.Value), ct);

    if (!result.Success)
    {
      await HttpContext.WriteCatalogFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(ExploreDto.FromEntity(result.Data!), ct);
  }
}

public sealed class CreateExploreRequest
{
  public string? Title { get; init; }
  public string? Description { get; init; }
  public string? Copyright { get; init; }
  public string? Url { get; init; }
  public Guid? CategoryId { get; init; }
}

public sealed class CreateExploreValidator : Validator<CreateExploreRequest>
{
  public CreateExploreValidator()
  {
    RuleFor(x => x.Title).NotEmpty().MinimumLength(2).MaximumLength(200);
    RuleFor(x => x.Description).NotEmpty().MinimumLength(3).MaximumLength(2000);
    RuleFor(x => x.Copyright).NotEmpty().MaximumLength(500);
    RuleFor(x => x.Url).NotEmpty().Must(x => Uri.TryCreate(x, UriKind.Absolute, out _)).WithMessage("Url must be a valid absolute URL.");
    RuleFor(x => x.CategoryId).NotEmpty();
  }
}
