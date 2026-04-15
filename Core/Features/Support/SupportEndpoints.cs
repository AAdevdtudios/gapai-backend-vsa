using Core.Infrastructure.Persistence.Support;
using FastEndpoints;

namespace Core.Features.Support;

public sealed class ListSupportArticlesEndpoint(SupportService supportService) : Endpoint<ListSupportArticlesRequest>
{
  private readonly SupportService _supportService = supportService;

  public override void Configure()
  {
    Get("/support");
    AllowAnonymous();
    Tags("Support");
  }

  public override async Task HandleAsync(ListSupportArticlesRequest req, CancellationToken ct)
  {
    var result = await _supportService.ListAsync(req.Category, ct);
    await HttpContext.Response.WriteAsJsonAsync(result, ct);
  }
}

public sealed class ListSupportArticlesRequest
{
  public string? Category { get; init; }
}

public sealed class ListSupportArticlesValidator : Validator<ListSupportArticlesRequest>
{
  public ListSupportArticlesValidator()
  {
    When(x => x.Category is not null, () =>
    {
      RuleFor(x => x.Category!)
        .Must(x => SupportCategories.Allowed.Contains(x.Trim().ToLowerInvariant()))
        .WithMessage("Invalid support category.");
    });
  }
}
