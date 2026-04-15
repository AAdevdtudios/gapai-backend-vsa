using Core.Infrastructure.Persistence.Feedback;
using Core.Infrastructure.Admin;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Feedback;

public sealed class SubmitFeedbackEndpoint(FeedbackService feedbackService) : Endpoint<SubmitFeedbackRequest>
{
  private readonly FeedbackService _feedbackService = feedbackService;

  public override void Configure()
  {
    Post("/feedback");
    Roles("user", "admin");
    Tags("Feedback");
  }

  public override async Task HandleAsync(SubmitFeedbackRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _feedbackService.SubmitAsync(actor, new CreateFeedbackModel(
      req.Category!,
      req.Title!,
      req.Description!,
      req.OverallExperienceRating), ct);

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(result.Data, ct);
  }
}

public sealed class ListFeedbackEndpoint(FeedbackService feedbackService) : Endpoint<ListFeedbackRequest>
{
  private readonly FeedbackService _feedbackService = feedbackService;

  public override void Configure()
  {
    Get("/feedback");
    Roles("user", "admin");
    Tags("Feedback");
  }

  public override async Task HandleAsync(ListFeedbackRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _feedbackService.ListAsync(actor, new FeedbackListQuery(req.Category, req.Status, req.Page, req.PageSize), ct);
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      count = result.Data!.Items.Count,
      totalCount = result.Data.TotalCount,
      page = result.Data.Page,
      pageSize = result.Data.PageSize,
      items = result.Data.Items
    }, ct);
  }
}

public sealed class ToggleFeedbackVoteEndpoint(FeedbackService feedbackService) : EndpointWithoutRequest
{
  private readonly FeedbackService _feedbackService = feedbackService;

  public override void Configure()
  {
    Post("/feedback/{feedbackId:guid}/vote");
    Roles("user", "admin");
    Tags("Feedback");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var feedbackId = Route<Guid>("feedbackId");
    if (feedbackId == Guid.Empty)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync("Invalid feedback id.", ct: ct);
      return;
    }

    var result = await _feedbackService.ToggleVoteAsync(actor, feedbackId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(result.Data, ct);
  }
}

public sealed class UpdateFeedbackStatusEndpoint(FeedbackService feedbackService, AdminPermissionService permissionService) : Endpoint<UpdateFeedbackStatusRequest>
{
  private readonly FeedbackService _feedbackService = feedbackService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/feedback/{feedbackId:guid}");
    Roles("admin", "superadmin");
    Tags("Feedback");
  }

  public override async Task HandleAsync(UpdateFeedbackStatusRequest req, CancellationToken ct)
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

    var result = await _feedbackService.UpdateStatusAsync(actor, new UpdateFeedbackStatusModel(req.FeedbackId, req.Status!, req.AdminResolution), ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = result.Message == "Admin role required." ? StatusCodes.Status403Forbidden : StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await HttpContext.Response.WriteAsJsonAsync(result.Data, ct);
  }
}

public sealed class AdminListFeedbackEndpoint(FeedbackService feedbackService, AdminPermissionService permissionService) : Endpoint<ListFeedbackRequest>
{
  private readonly FeedbackService _feedbackService = feedbackService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/feedback");
    Roles("admin", "superadmin");
    Tags("Feedback");
  }

  public override async Task HandleAsync(ListFeedbackRequest req, CancellationToken ct)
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

    var result = await _feedbackService.ListAsync(actor, new FeedbackListQuery(req.Category, req.Status, req.Page, req.PageSize), ct);
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      count = result.Data!.Items.Count,
      totalCount = result.Data.TotalCount,
      page = result.Data.Page,
      pageSize = result.Data.PageSize,
      items = result.Data.Items
    }, ct);
  }
}

public sealed class SubmitFeedbackRequest
{
  public string? Category { get; init; }
  public string? Title { get; init; }
  public string? Description { get; init; }
  public int OverallExperienceRating { get; init; }
}

public sealed class SubmitFeedbackValidator : Validator<SubmitFeedbackRequest>
{
  public SubmitFeedbackValidator()
  {
    RuleFor(x => x.Category)
      .NotEmpty()
      .Must(x => x is not null && FeedbackCategories.Allowed.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid feedback category.");
    RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
    RuleFor(x => x.Description).NotEmpty().MaximumLength(5000);
    RuleFor(x => x.OverallExperienceRating).InclusiveBetween(1, 5);
  }
}

public sealed class ListFeedbackRequest
{
  public string? Category { get; init; }
  public string? Status { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class ListFeedbackValidator : Validator<ListFeedbackRequest>
{
  public ListFeedbackValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
    When(x => x.Category is not null, () =>
    {
      RuleFor(x => x.Category!)
        .Must(x => FeedbackCategories.Allowed.Contains(x.Trim().ToLowerInvariant()))
        .WithMessage("Invalid feedback category.");
    });
    When(x => x.Status is not null, () =>
    {
      RuleFor(x => x.Status!)
        .Must(x => FeedbackStatuses.Allowed.Contains(x.Trim().ToLowerInvariant()))
        .WithMessage("Invalid feedback status.");
    });
  }
}

public sealed class UpdateFeedbackStatusRequest
{
  public Guid FeedbackId { get; init; }
  public string? Status { get; init; }
  public string? AdminResolution { get; init; }
}

public sealed class UpdateFeedbackStatusValidator : Validator<UpdateFeedbackStatusRequest>
{
  public UpdateFeedbackStatusValidator()
  {
    RuleFor(x => x.FeedbackId).NotEmpty();
    RuleFor(x => x.Status)
      .NotEmpty()
      .Must(x => x is not null && FeedbackStatuses.Allowed.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid feedback status.");
    RuleFor(x => x.AdminResolution).MaximumLength(5000);
  }
}
