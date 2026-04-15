using Core.Domain.Entities;
using Core.Infrastructure.Persistence.UsersLibrary;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.LibraryItems.Create;

public sealed class CreateLibraryItemEndpoint(LibraryService libraryService) : Endpoint<CreateLibraryItemRequest>
{
  private readonly LibraryService _libraryService = libraryService;

  public override void Configure()
  {
    Post("/library/create");
    Roles("user", "admin");
    AllowFileUploads();
    Tags("LibraryItems");
  }

  public override async Task HandleAsync(CreateLibraryItemRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _libraryService.Create(actor, new CreateLibraryModel(
      req.Title!,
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

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(LibraryItemsResponse.FromEntity(result.Data!), ct);
  }
}

public sealed class CreateLibraryItemRequest
{
  public string? Title { get; init; }
  public LibraryItemType Type { get; init; } = LibraryItemType.Note;
  public string? Content { get; init; }
  public string? Url { get; init; }
  public string? DocsUrl { get; init; }
  public IFormFile? File { get; init; }
}

public sealed class CreateLibraryItemValidator : Validator<CreateLibraryItemRequest>
{
  public CreateLibraryItemValidator()
  {
    RuleFor(x => x.Title).NotEmpty().MinimumLength(2).MaximumLength(160);
    RuleFor(x => x.Type).IsInEnum();

    When(x => x.Type == LibraryItemType.Url, () =>
    {
      RuleFor(x => x.Url)
        .NotEmpty()
        .Must(LibraryUrlPolicy.IsAllowedLibraryUrl)
        .WithMessage("Url must be a valid http/https URL for a normal website or PDF.");
    });

    When(x => x.Type == LibraryItemType.Note && x.Content is not null, () =>
    {
      RuleFor(x => x.Content!).MaximumLength(10000);
    });

    When(x => x.Type == LibraryItemType.Docs, () =>
    {
      RuleFor(x => x)
        .Must(x => x.File is not null || !string.IsNullOrWhiteSpace(x.DocsUrl))
        .WithMessage("File or docsUrl is required for Docs type.");

      RuleFor(x => x)
        .Must(x => !(x.File is not null && !string.IsNullOrWhiteSpace(x.DocsUrl)))
        .WithMessage("Provide either file or docsUrl, not both.");

      When(x => !string.IsNullOrWhiteSpace(x.DocsUrl), () =>
      {
        RuleFor(x => x.DocsUrl!)
          .Must(LibraryUrlPolicy.IsAllowedDocsUrl)
          .WithMessage("docsUrl must be a valid http/https PDF URL.");
      });
    });
  }
}
