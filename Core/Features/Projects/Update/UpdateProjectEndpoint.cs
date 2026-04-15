using Core.Domain.Entities;
using Core.Infrastructure.Persistence.Projects;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.Update;

public sealed class UpdateProjectEndpoint(ProjectService service) : Endpoint<UpdateProjectRequest>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Patch("/projects/{projectId:guid}");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(UpdateProjectRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _service.Update(actor, new UpdateProjectModel(
      req.ProjectId,
      req.Title,
      req.Description,
      req.Icon,
      req.Color,
      req.Start,
      req.End,
      req.LibraryIds,
      req.ReplaceLibraries), ct);

    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(ProjectResponse.FromModel(result.Data!), ct);
  }
}

public sealed class UpdateProjectRequest
{
  public Guid ProjectId { get; init; }
  public string? Title { get; init; }
  public string? Description { get; init; }
  public ProjectIcons? Icon { get; init; }
  public string? Color { get; init; }
  public DateTimeOffset? Start { get; init; }
  public DateTimeOffset? End { get; init; }
  public IReadOnlyList<Guid>? LibraryIds { get; init; }
  public bool ReplaceLibraries { get; init; }
}

public sealed class UpdateProjectValidator : Validator<UpdateProjectRequest>
{
  public UpdateProjectValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();

    RuleFor(x => x).Must(x =>
      x.Title is not null ||
      x.Description is not null ||
      x.Icon.HasValue ||
      x.Color is not null ||
      x.Start.HasValue ||
      x.End.HasValue ||
      x.LibraryIds is not null)
      .WithMessage("Provide at least one field to update.");

    When(x => x.Title is not null, () =>
    {
      RuleFor(x => x.Title!).NotEmpty().MaximumLength(200);
    });

    When(x => x.Description is not null, () =>
    {
      RuleFor(x => x.Description!).MaximumLength(2000);
    });

    When(x => x.Color is not null, () =>
    {
      RuleFor(x => x.Color!).Must(IsHexColor)
        .WithMessage("Color must be a 6-char hex value, with or without #.");
    });

    RuleFor(x => x.LibraryIds).Must(ids => ids is null || ids.Distinct().Count() == ids.Count)
      .WithMessage("LibraryIds must not contain duplicates.");
  }

  private static bool IsHexColor(string value)
  {
    var color = value.Trim().TrimStart('#');
    return color.Length == 6 && color.All(c => Uri.IsHexDigit(c));
  }
}
