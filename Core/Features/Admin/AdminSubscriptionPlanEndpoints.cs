using System.Text.Json;
using Core.Domain.Entities.Subscriptions;
using Core.Infrastructure;
using Core.Infrastructure.Admin;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Admin;

public sealed class AdminListSubscriptionPlansEndpoint(AppDbContext db, AdminPermissionService permissionService) : EndpointWithoutRequest
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/subscription/plans");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    var items = await _db.SubscriptionPlans
      .AsNoTracking()
      .OrderBy(x => x.SortOrder)
      .Select(x => new
      {
        x.Code,
        x.Name,
        x.PriceUsdCents,
        marketingFeatures = SubscriptionPlanMarketing.ParseCsv(x.MarketingFeaturesCsv),
        marketingFeaturesCsv = x.MarketingFeaturesCsv,
        marketingCtaUrl = x.MarketingCtaUrl,
        x.MonthlyQuestionLimit,
        x.MonthlyEssayLimit,
        x.DocumentLimit,
        x.MonthlyProcessedPageLimit,
        x.HasCompetitiveFeatures,
        x.HasDeepAnalytics,
        allowedChatTiers = DeserializeTiers(x.AllowedChatTiersJson),
        x.SortOrder,
        x.IsActive,
        x.CreatedAtUtc
      })
      .ToListAsync(ct);

    await Send.OkAsync(new { count = items.Count, items }, ct);
  }

  private static IReadOnlyList<string> DeserializeTiers(string json)
  {
    try
    {
      return JsonSerializer.Deserialize<string[]>(json) ?? [];
    }
    catch
    {
      return [];
    }
  }
}

public sealed class AdminPatchSubscriptionPlanEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchSubscriptionPlanRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/subscription/plans/{planCode}");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchSubscriptionPlanRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    req.PlanCode = Route<string>("planCode");
    var code = (req.PlanCode ?? string.Empty).Trim().ToLowerInvariant();
    if (string.IsNullOrWhiteSpace(code))
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Invalid plan code.", ct);
      return;
    }

    var plan = await _db.SubscriptionPlans.SingleOrDefaultAsync(x => x.Code.ToLower() == code, ct);
    if (plan is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Plan not found.", ct: ct);
      return;
    }

    var before = new
    {
      plan.Name,
      plan.PriceUsdCents,
      plan.MarketingFeaturesCsv,
      plan.MarketingCtaUrl,
      plan.MonthlyQuestionLimit,
      plan.MonthlyEssayLimit,
      plan.DocumentLimit,
      plan.MonthlyProcessedPageLimit,
      plan.HasCompetitiveFeatures,
      plan.HasDeepAnalytics,
      plan.AllowedChatTiersJson,
      plan.SortOrder,
      plan.IsActive
    };

    if (req.Name is not null) plan.Name = req.Name.Trim();
    if (req.PriceUsdCents.HasValue) plan.PriceUsdCents = Math.Max(0, req.PriceUsdCents.Value);

    if (req.MarketingFeaturesCsv is not null)
    {
      plan.MarketingFeaturesCsv = SubscriptionPlanMarketing.NormalizeCsv(req.MarketingFeaturesCsv);
    }
    else if (req.MarketingFeatures is not null)
    {
      plan.MarketingFeaturesCsv = SubscriptionPlanMarketing.NormalizeCsv(string.Join(", ", req.MarketingFeatures));
    }

    if (req.MarketingCtaUrl is not null)
    {
      var url = req.MarketingCtaUrl.Trim();
      if (!string.IsNullOrWhiteSpace(url) && !IsValidPublicUrl(url))
      {
        await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Invalid marketingCtaUrl. Must be an absolute http/https URL.", ct);
        return;
      }

      plan.MarketingCtaUrl = url;
    }

    if (req.MonthlyQuestionLimit.HasValue) plan.MonthlyQuestionLimit = Math.Max(0, req.MonthlyQuestionLimit.Value);
    if (req.MonthlyEssayLimit.HasValue) plan.MonthlyEssayLimit = Math.Max(0, req.MonthlyEssayLimit.Value);
    if (req.DocumentLimit.HasValue) plan.DocumentLimit = Math.Max(0, req.DocumentLimit.Value);
    if (req.MonthlyProcessedPageLimit.HasValue) plan.MonthlyProcessedPageLimit = Math.Max(0, req.MonthlyProcessedPageLimit.Value);
    if (req.HasCompetitiveFeatures.HasValue) plan.HasCompetitiveFeatures = req.HasCompetitiveFeatures.Value;
    if (req.HasDeepAnalytics.HasValue) plan.HasDeepAnalytics = req.HasDeepAnalytics.Value;

    if (req.AllowedChatTiers is not null)
    {
      var tiers = req.AllowedChatTiers
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Select(x => x.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
      plan.AllowedChatTiersJson = JsonSerializer.Serialize(tiers);
    }

    if (req.SortOrder.HasValue) plan.SortOrder = Math.Max(0, req.SortOrder.Value);
    if (req.IsActive.HasValue) plan.IsActive = req.IsActive.Value;

    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "subscription.plan.patch", "SubscriptionPlan", plan.Code, before, new
    {
      plan.Name,
      plan.PriceUsdCents,
      plan.MarketingFeaturesCsv,
      plan.MarketingCtaUrl,
      plan.MonthlyQuestionLimit,
      plan.MonthlyEssayLimit,
      plan.DocumentLimit,
      plan.MonthlyProcessedPageLimit,
      plan.HasCompetitiveFeatures,
      plan.HasDeepAnalytics,
      plan.AllowedChatTiersJson,
      plan.SortOrder,
      plan.IsActive
    }, ct);

    await Send.OkAsync(new
    {
      plan.Code,
      plan.Name,
      plan.PriceUsdCents,
      marketingFeatures = SubscriptionPlanMarketing.ParseCsv(plan.MarketingFeaturesCsv),
      marketingCtaUrl = plan.MarketingCtaUrl,
      plan.MonthlyQuestionLimit,
      plan.MonthlyEssayLimit,
      plan.DocumentLimit,
      plan.MonthlyProcessedPageLimit,
      plan.HasCompetitiveFeatures,
      plan.HasDeepAnalytics,
      allowedChatTiers = JsonSerializer.Deserialize<string[]>(plan.AllowedChatTiersJson) ?? [],
      plan.SortOrder,
      plan.IsActive
    }, ct);
  }

  private static bool IsValidPublicUrl(string url)
    => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
       (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase));
}

public sealed class AdminPatchSubscriptionPlanRequest
{
  public string? PlanCode { get; set; }
  public string? Name { get; init; }
  public int? PriceUsdCents { get; init; }

  public string? MarketingFeaturesCsv { get; init; }
  public IReadOnlyList<string>? MarketingFeatures { get; init; }
  public string? MarketingCtaUrl { get; init; }

  public int? MonthlyQuestionLimit { get; init; }
  public int? MonthlyEssayLimit { get; init; }
  public int? DocumentLimit { get; init; }
  public int? MonthlyProcessedPageLimit { get; init; }
  public bool? HasCompetitiveFeatures { get; init; }
  public bool? HasDeepAnalytics { get; init; }
  public IReadOnlyList<string>? AllowedChatTiers { get; init; }
  public int? SortOrder { get; init; }
  public bool? IsActive { get; init; }
}

public sealed class AdminPatchSubscriptionPlanValidator : Validator<AdminPatchSubscriptionPlanRequest>
{
  public AdminPatchSubscriptionPlanValidator()
  {
    RuleFor(x => x.PlanCode).NotEmpty();
    RuleFor(x => x.Name).MaximumLength(64);
    RuleFor(x => x.MarketingFeaturesCsv).MaximumLength(2000);
    RuleFor(x => x.MarketingCtaUrl).MaximumLength(1000);
    RuleFor(x => x.AllowedChatTiers).Must(x => x is null || x.Count <= 20);
  }
}
