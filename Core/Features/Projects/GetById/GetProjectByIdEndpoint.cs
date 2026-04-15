using Core.Infrastructure.Persistence.Projects;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.GetById;

public sealed class GetProjectByIdEndpoint(ProjectService service) : Endpoint<GetProjectByIdRequest>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(GetProjectByIdRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _service.GetById(actor, req.ProjectId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(ProjectResponse.FromModel(result.Data!), ct);
  }
}

public sealed class GetProjectByIdRequest
{
  public required Guid ProjectId { get; init; }
}
