using Core.Infrastructure.Persistence.Projects;
using Core.Features.Projects.Libraries;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.AvailableLibraries;

public sealed class ListAvailableProjectLibrariesEndpoint(ProjectService service) : Endpoint<ListAvailableProjectLibrariesRequest>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Get("/projects/available-libraries");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(ListAvailableProjectLibrariesRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _service.ListAvailableLibraries(actor, new AvailableProjectLibrariesQuery(
      req.ProjectId,
      req.Search,
      ProjectLibraryFilterParser.Parse(req.Filter, ProjectLibraryFilter.ExcludeNotes),
      req.Page,
      req.PageSize), ct);

    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    var data = result.Data!;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      count = data.TotalCount,
      page = data.Page,
      pageSize = data.PageSize,
      items = data.Items
    }, ct);
  }
}

public sealed class ListAvailableProjectLibrariesRequest
{
  public Guid? ProjectId { get; init; }
  public string? Search { get; init; }
  public string? Filter { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class ListAvailableProjectLibrariesValidator : Validator<ListAvailableProjectLibrariesRequest>
{
  public ListAvailableProjectLibrariesValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
  }
}
