using Core.Features.Projects;
using Core.Infrastructure.Persistence.Projects;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.Libraries;

public sealed class RemoveProjectLibraryEndpoint(ProjectService service) : Endpoint<RemoveProjectLibraryRequest>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Delete("/projects/{projectId:guid}/libraries/{libraryItemId:guid}");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(RemoveProjectLibraryRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _service.DetachLibrary(actor, req.ProjectId, req.LibraryItemId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(ProjectResponse.FromModel(result.Data!), ct);
  }
}

public sealed class RemoveProjectLibraryRequest
{
  public Guid ProjectId { get; init; }
  public Guid LibraryItemId { get; init; }
}

public sealed class RemoveProjectLibraryValidator : Validator<RemoveProjectLibraryRequest>
{
  public RemoveProjectLibraryValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.LibraryItemId).NotEmpty();
  }
}
