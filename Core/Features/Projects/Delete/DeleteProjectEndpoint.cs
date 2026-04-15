using Core.Infrastructure.Persistence.Projects;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.Delete;

public sealed class DeleteProjectEndpoint(ProjectService service) : Endpoint<DeleteProjectRequest>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Delete("/projects/{projectId:guid}");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(DeleteProjectRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _service.Delete(actor, req.ProjectId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(new { message = result.Message }, ct);
  }
}

public sealed class DeleteProjectRequest
{
  public required Guid ProjectId { get; init; }
}
