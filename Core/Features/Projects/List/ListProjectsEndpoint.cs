using Core.Infrastructure.Persistence.Projects;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.List;

public sealed class ListProjectsEndpoint(ProjectService service) : Endpoint<ListProjectsRequest, ListProjectsResponse>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Get("/projects");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(ListProjectsRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _service.List(actor, new ProjectListQuery(req.Search, req.Page, req.PageSize), ct);
    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    var data = result.Data!;
    var items = data.Items.Select(ProjectResponse.FromModel).ToList();

    await Send.OkAsync(new ListProjectsResponse(
      Count: items.Count,
      TotalCount: data.TotalCount,
      Page: data.Page,
      PageSize: data.PageSize,
      Items: items), ct);
  }
}

public sealed record ListProjectsResponse(
  int Count,
  int TotalCount,
  int Page,
  int PageSize,
  IReadOnlyList<ProjectResponse> Items);

public sealed class ListProjectsRequest
{
  public string? Search { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class ListProjectsValidator : Validator<ListProjectsRequest>
{
  public ListProjectsValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
  }
}
