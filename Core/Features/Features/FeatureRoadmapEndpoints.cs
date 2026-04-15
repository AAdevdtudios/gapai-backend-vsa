using Core.Infrastructure.Admin;
using Core.Infrastructure.Persistence.Features;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Features;

public sealed class ListFeatureRequestsEndpoint(FeatureRoadmapService roadmap) : Endpoint<FeatureListRequest, PagedResponse<FeatureCard>>
{
  private readonly FeatureRoadmapService _roadmap = roadmap;

  public override void Configure()
  {
    Get("/features/requests");
    AllowAnonymous();
    Tags("Features");
  }

  public override async Task HandleAsync(FeatureListRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    var page = req.Page <= 0 ? 1 : req.Page;
    var pageSize = req.PageSize <= 0 ? 20 : req.PageSize;
    var result = await _roadmap.ListFeatureRequestsAsync(actor, page, pageSize, ct);
    await Send.OkAsync(result, ct);
  }
}

public sealed class ListComingSoonEndpoint(FeatureRoadmapService roadmap) : Endpoint<FeatureListRequest, PagedResponse<FeatureCard>>
{
  private readonly FeatureRoadmapService _roadmap = roadmap;

  public override void Configure()
  {
    Get("/features/coming-soon");
    AllowAnonymous();
    Tags("Features");
  }

  public override async Task HandleAsync(FeatureListRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    var page = req.Page <= 0 ? 1 : req.Page;
    var pageSize = req.PageSize <= 0 ? 20 : req.PageSize;
    var result = await _roadmap.ListComingSoonAsync(actor, page, pageSize, ct);
    await Send.OkAsync(result, ct);
  }
}

public sealed class AdminCreateComingSoonEndpoint(FeatureRoadmapService roadmap, AdminPermissionService permissionService) : Endpoint<CreateComingSoonRequest, FeatureCard>
{
  private readonly FeatureRoadmapService _roadmap = roadmap;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/features/coming-soon");
    Roles("admin", "superadmin");
    Tags("Features");
  }

  public override async Task HandleAsync(CreateComingSoonRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    if (!await _permissionService.HasFeatureAsync(actor.UserId, AdminFeatureKeys.FeedbackManage, ct))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await HttpContext.WriteErrorAsync("Missing required admin permission.", ct: ct);
      return;
    }

    var result = await _roadmap.CreateComingSoonAsync(actor, new CreateComingSoonModel(
      req.Title!,
      req.Description!,
      req.Icon!,
      req.LongDescription!,
      req.Status!,
      req.Eta,
      req.Category!), ct);

    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(result.Data, ct);
  }
}

public sealed class AdminPatchComingSoonEndpoint(FeatureRoadmapService roadmap, AdminPermissionService permissionService) : Endpoint<PatchComingSoonRequest, FeatureCard>
{
  private readonly FeatureRoadmapService _roadmap = roadmap;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/features/coming-soon/{id:guid}");
    Roles("admin", "superadmin");
    Tags("Features");
  }

  public override async Task HandleAsync(PatchComingSoonRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    if (!await _permissionService.HasFeatureAsync(actor.UserId, AdminFeatureKeys.FeedbackManage, ct))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await HttpContext.WriteErrorAsync("Missing required admin permission.", ct: ct);
      return;
    }

    var result = await _roadmap.PatchComingSoonAsync(actor, req.Id, new PatchComingSoonModel(
      req.Title,
      req.Description,
      req.Icon,
      req.LongDescription,
      req.Status,
      req.Eta,
      req.Category), ct);

    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class AdminPromoteFeatureRequestEndpoint(FeatureRoadmapService roadmap, AdminPermissionService permissionService) : Endpoint<PromoteFeatureRequestRequest, FeatureCard>
{
  private readonly FeatureRoadmapService _roadmap = roadmap;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/features/{feedbackId:guid}/promote-to-coming-soon");
    Roles("admin", "superadmin");
    Tags("Features");
  }

  public override async Task HandleAsync(PromoteFeatureRequestRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    if (!await _permissionService.HasFeatureAsync(actor.UserId, AdminFeatureKeys.FeedbackManage, ct))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await HttpContext.WriteErrorAsync("Missing required admin permission.", ct: ct);
      return;
    }

    var result = await _roadmap.PromoteFeatureRequestAsync(actor, req.FeedbackId, new PromoteToComingSoonModel(
      req.Icon!,
      req.LongDescription!,
      req.Status!,
      req.Eta,
      req.Category!), ct);

    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class FeatureListRequest
{
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class FeatureListValidator : Validator<FeatureListRequest>
{
  public FeatureListValidator()
  {
    RuleFor(x => x.Page).GreaterThan(0);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
  }
}

public sealed class CreateComingSoonRequest
{
  public string? Icon { get; init; }
  public string? Title { get; init; }
  public string? Description { get; init; }
  public string? LongDescription { get; init; }
  public string? Status { get; init; } // in-progress|planned|exploring
  public string? Eta { get; init; } // e.g. "Q2 2026"
  public string? Category { get; init; } // e.g. "AI"
}

public sealed class CreateComingSoonValidator : Validator<CreateComingSoonRequest>
{
  private static readonly HashSet<string> AllowedStatus = new(StringComparer.OrdinalIgnoreCase) { "in-progress", "planned", "exploring" };

  public CreateComingSoonValidator()
  {
    RuleFor(x => x.Icon).NotEmpty().MaximumLength(80);
    RuleFor(x => x.Title).NotEmpty().MaximumLength(120);
    RuleFor(x => x.Description).NotEmpty().MaximumLength(500);
    RuleFor(x => x.LongDescription).NotEmpty().MaximumLength(5000);
    RuleFor(x => x.Status).NotEmpty().Must(x => x is not null && AllowedStatus.Contains(x.Trim())).WithMessage("status must be in-progress|planned|exploring.");
    RuleFor(x => x.Eta).MaximumLength(32);
    RuleFor(x => x.Category).NotEmpty().MaximumLength(32);
  }
}

public sealed class PatchComingSoonRequest
{
  public Guid Id { get; init; }
  public string? Icon { get; init; }
  public string? Title { get; init; }
  public string? Description { get; init; }
  public string? LongDescription { get; init; }
  public string? Status { get; init; }
  public string? Eta { get; init; }
  public string? Category { get; init; }
}

public sealed class PatchComingSoonValidator : Validator<PatchComingSoonRequest>
{
  private static readonly HashSet<string> AllowedStatus = new(StringComparer.OrdinalIgnoreCase) { "in-progress", "planned", "exploring" };

  public PatchComingSoonValidator()
  {
    RuleFor(x => x.Id).NotEmpty();
    RuleFor(x => x.Icon).MaximumLength(80);
    RuleFor(x => x.Title).MaximumLength(120);
    RuleFor(x => x.Description).MaximumLength(500);
    RuleFor(x => x.LongDescription).MaximumLength(5000);
    When(x => x.Status is not null, () =>
    {
      RuleFor(x => x.Status!).Must(x => AllowedStatus.Contains(x.Trim())).WithMessage("status must be in-progress|planned|exploring.");
    });
    RuleFor(x => x.Eta).MaximumLength(32);
    RuleFor(x => x.Category).MaximumLength(32);
  }
}

public sealed class PromoteFeatureRequestRequest
{
  public Guid FeedbackId { get; init; }
  public string? Icon { get; init; }
  public string? LongDescription { get; init; }
  public string? Status { get; init; }
  public string? Eta { get; init; }
  public string? Category { get; init; }
}

public sealed class PromoteFeatureRequestValidator : Validator<PromoteFeatureRequestRequest>
{
  private static readonly HashSet<string> AllowedStatus = new(StringComparer.OrdinalIgnoreCase) { "in-progress", "planned", "exploring" };

  public PromoteFeatureRequestValidator()
  {
    RuleFor(x => x.FeedbackId).NotEmpty();
    RuleFor(x => x.Icon).NotEmpty().MaximumLength(80);
    RuleFor(x => x.LongDescription).NotEmpty().MaximumLength(5000);
    RuleFor(x => x.Status).NotEmpty().Must(x => x is not null && AllowedStatus.Contains(x.Trim())).WithMessage("status must be in-progress|planned|exploring.");
    RuleFor(x => x.Eta).MaximumLength(32);
    RuleFor(x => x.Category).NotEmpty().MaximumLength(32);
  }
}
