using Core.Domain.Entities;
using Core.Infrastructure.Persistence.UsersLibrary;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.LibraryItems.Update;

public sealed class UpdateLibraryItemEndpoint(LibraryService libraryService) : Endpoint<UpdateLibraryItemRequest>
{
  private readonly LibraryService _libraryService = libraryService;

  public override void Configure()
  {
    Patch("/library/items/{libraryItemId:guid}");
    Roles("user", "admin");
    AllowFileUploads();
    Tags("LibraryItems");
  }

  public override async Task HandleAsync(UpdateLibraryItemRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _libraryService.Update(actor, new UpdateLibraryModel(
      req.LibraryItemId,
      req.Title,
      req.Type,
      req.Content,
      req.Url,
      req.DocsUrl,
      req.File), ct);

    if (!result.Success)
    {
      await HttpContext.WriteLibraryItemFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(LibraryItemsResponse.FromEntity(result.Data!), ct);
  }
}

public sealed class UpdateLibraryItemRequest
{
  public Guid LibraryItemId { get; init; }
  public string? Title { get; init; }
  public LibraryItemType? Type { get; init; }
  public string? Content { get; init; }
  public string? Url { get; init; }
  public string? DocsUrl { get; init; }
  public IFormFile? File { get; init; }
}

public sealed class UpdateLibraryItemValidator : Validator<UpdateLibraryItemRequest>
{
  public UpdateLibraryItemValidator()
  {
    RuleFor(x => x.LibraryItemId).NotEmpty();

    RuleFor(x => x).Must(x =>
      x.Title is not null ||
      x.Type.HasValue ||
      x.Content is not null ||
      x.Url is not null ||
      x.DocsUrl is not null ||
      x.File is not null)
      .WithMessage("Provide at least one field to update.");

    When(x => x.Title is not null, () =>
    {
      RuleFor(x => x.Title!).NotEmpty().MaximumLength(200);
    });

    When(x => x.Content is not null, () =>
    {
      RuleFor(x => x.Content!).MaximumLength(10000);
    });

    When(x => x.Url is not null, () =>
    {
      RuleFor(x => x.Url!)
        .Must(url => string.IsNullOrWhiteSpace(url) || LibraryUrlPolicy.IsAllowedLibraryUrl(url))
        .WithMessage("Url must be a valid http/https URL for a normal website or PDF.");
    });

    When(x => x.DocsUrl is not null, () =>
    {
      RuleFor(x => x.DocsUrl!)
        .Must(url => string.IsNullOrWhiteSpace(url) || LibraryUrlPolicy.IsAllowedDocsUrl(url))
        .WithMessage("docsUrl must be a valid http/https PDF URL.");
    });

    RuleFor(x => x)
      .Must(x => !(x.File is not null && x.DocsUrl is not null))
      .WithMessage("Provide either file or docsUrl, not both.");
  }
}
