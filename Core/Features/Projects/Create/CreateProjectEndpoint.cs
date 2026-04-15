using Core.Domain.Entities;
using Core.Infrastructure.Persistence.Projects;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Projects.Create;

public sealed class CreateProjectEndpoint(ProjectService service) : Endpoint<CreateProjectRequest>
{
  private readonly ProjectService _service = service;

  public override void Configure()
  {
    Post("/projects");
    Roles("user", "admin");
    Tags("Projects");
  }

  public override async Task HandleAsync(CreateProjectRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

  var result = await _service.Create(actor, new CreateProjectModel(
      req.Title!,
      req.Description,
      req.Icon,
      req.Color,
      req.Start,
      req.End,
      req.LibraryIds), ct);

    if (!result.Success)
    {
      await HttpContext.WriteProjectFailureAsync(result.Failure, result.Message, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(ProjectResponse.FromModel(result.Data!), ct);
  }
}

public sealed class CreateProjectRequest
{
  public string? Title { get; init; }
  public string? Description { get; init; }
  public ProjectIcons Icon { get; init; } = ProjectIcons.GraduationCap;
  public string? Color { get; init; }
  public DateTimeOffset Start { get; init; } = DateTimeOffset.UtcNow;
  public DateTimeOffset? End { get; init; }
  public IReadOnlyList<Guid>? LibraryIds { get; init; }
}

public sealed class CreateProjectValidator : Validator<CreateProjectRequest>
{
  public CreateProjectValidator()
  {
    RuleFor(x => x.Title).NotEmpty().MinimumLength(2).MaximumLength(200);
    RuleFor(x => x.Description).MaximumLength(2000);
    RuleFor(x => x.Color).Must(x => string.IsNullOrWhiteSpace(x) || IsHexColor(x))
      .WithMessage("Color must be a 6-char hex value, with or without #.");
    RuleFor(x => x.End).Must((x, end) => !end.HasValue || end.Value >= x.Start)
      .WithMessage("End date cannot be before start date.");
    RuleFor(x => x.LibraryIds).Must(ids => ids is null || ids.Distinct().Count() == ids.Count)
      .WithMessage("LibraryIds must not contain duplicates.");
  }

  private static bool IsHexColor(string value)
  {
    var color = value.Trim().TrimStart('#');
    return color.Length == 6 && color.All(c => Uri.IsHexDigit(c));
  }
}
