using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Subscriptions;

public sealed class ListSubscriptionPlansEndpoint(SubscriptionService subscriptionService) : EndpointWithoutRequest
{
  private readonly SubscriptionService _subscriptionService = subscriptionService;

  public override void Configure()
  {
    Get("/subscription/plans");
    AllowAnonymous();
    Tags("Subscriptions");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var plans = await _subscriptionService.ListPlansAsync(ct);
    await Send.OkAsync(plans.Select(x => new
    {
      x.Code,
      x.Name,
      x.PriceUsdCents,
      marketingFeatures = SubscriptionPlanMarketing.ParseCsv(x.MarketingFeaturesCsv),
      marketingCtaUrl = x.MarketingCtaUrl,
      x.MonthlyQuestionLimit,
      x.MonthlyEssayLimit,
      x.DocumentLimit,
      x.MonthlyProcessedPageLimit,
      x.HasCompetitiveFeatures,
      x.HasDeepAnalytics
    }).ToList(), ct);
  }
}

public sealed class GetMySubscriptionEndpoint(SubscriptionService subscriptionService) : EndpointWithoutRequest
{
  private readonly SubscriptionService _subscriptionService = subscriptionService;

  public override void Configure()
  {
    Get("/subscription/me");
    Roles("user", "admin");
    Tags("Subscriptions");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var summary = await _subscriptionService.GetSummaryAsync(actor, ct);
    await Send.OkAsync(summary, ct);
  }
}

public sealed class AssignUserSubscriptionEndpoint(SubscriptionService subscriptionService) : Endpoint<AssignUserSubscriptionRequest>
{
  private readonly SubscriptionService _subscriptionService = subscriptionService;

  public override void Configure()
  {
    Patch("/admin/subscription/users/{userId:guid}/assign-plan");
    Roles("admin");
    Tags("Subscriptions");
  }

  public override async Task HandleAsync(AssignUserSubscriptionRequest req, CancellationToken ct)
  {
    var ok = await _subscriptionService.AssignPlanAsync(req.UserId, req.PlanCode!.Trim().ToLowerInvariant(), req.DiscountPercent, req.UnlimitedTesting, ct);
    if (!ok)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync("Invalid plan code.", ct: ct);
      return;
    }

    await Send.OkAsync(new
    {
      req.UserId,
      req.PlanCode,
      req.DiscountPercent,
      req.UnlimitedTesting
    }, ct);
  }
}

public sealed class AssignUserSubscriptionRequest
{
  public Guid UserId { get; init; }
  public string? PlanCode { get; init; }
  public int DiscountPercent { get; init; }
  public bool UnlimitedTesting { get; init; }
}

public sealed class AssignUserSubscriptionValidator : Validator<AssignUserSubscriptionRequest>
{
  public AssignUserSubscriptionValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
    RuleFor(x => x.PlanCode)
      .NotEmpty()
      .Must(x => x is "free" or "basic" or "pro");
    RuleFor(x => x.DiscountPercent).InclusiveBetween(0, 100);
  }
}
