using System.Text.Json;
using Core.Domain.Entities;
using Core.Domain.Entities.Adaptive;
using Core.Domain.Entities.Subscriptions;
using Core.Infrastructure.Persistence.Adaptive;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Subscriptions;

public sealed class SubscriptionService(
  AppDbContext db,
  SubscriptionOptions options,
  IWebHostEnvironment environment)
{
  private readonly AppDbContext _db = db;
  private readonly SubscriptionOptions _options = options;
  private readonly IWebHostEnvironment _environment = environment;

  public async Task SeedPlansIfMissingAsync(CancellationToken ct = default)
  {
    if (await _db.SubscriptionPlans.AnyAsync(ct))
    {
      return;
    }

    var plans = new[]
    {
      new SubscriptionPlan
      {
        Code = "free",
        Name = "Free",
        PriceUsdCents = 0,
        MarketingFeaturesCsv = "25 questions/month, 3 documents, 50 processed pages, Basic chat",
        MonthlyQuestionLimit = 25,
        MonthlyEssayLimit = 5,
        DocumentLimit = 3,
        MonthlyProcessedPageLimit = 50,
        HasCompetitiveFeatures = false,
        HasDeepAnalytics = false,
        AllowedChatTiersJson = JsonSerializer.Serialize(new[] { "local-basic" }),
        SortOrder = 1
      },
      new SubscriptionPlan
      {
        Code = "basic",
        Name = "Basic",
        PriceUsdCents = 700,
        MarketingFeaturesCsv = "250 questions/month, 10 documents, 1,000 processed pages, Standard AI chat tiers",
        MonthlyQuestionLimit = 250,
        MonthlyEssayLimit = 40,
        DocumentLimit = 10,
        MonthlyProcessedPageLimit = 1000,
        HasCompetitiveFeatures = false,
        HasDeepAnalytics = false,
        AllowedChatTiersJson = JsonSerializer.Serialize(new[] { "local-basic", "openai-standard", "google-standard" }),
        SortOrder = 2
      },
      new SubscriptionPlan
      {
        Code = "pro",
        Name = "Pro",
        PriceUsdCents = 2400,
        MarketingFeaturesCsv = "2,000 questions/month, 100 documents, 10,000 processed pages, Premium AI tiers, Deep analytics",
        MonthlyQuestionLimit = 2000,
        MonthlyEssayLimit = 250,
        DocumentLimit = 100,
        MonthlyProcessedPageLimit = 10000,
        HasCompetitiveFeatures = true,
        HasDeepAnalytics = true,
        AllowedChatTiersJson = JsonSerializer.Serialize(new[] { "local-basic", "openai-standard", "google-standard", "openai-premium", "google-premium" }),
        SortOrder = 3
      }
    };

    await _db.SubscriptionPlans.AddRangeAsync(plans, ct);
    await _db.SaveChangesAsync(ct);
  }

  public async Task EnsureFreeSubscriptionAsync(Guid userId, CancellationToken ct = default)
  {
    var exists = await _db.UserSubscriptions.AnyAsync(x => x.UserId == userId, ct);
    if (exists)
    {
      return;
    }

    var (start, end) = GetDefaultPeriod();
    await _db.UserSubscriptions.AddAsync(new UserSubscription
    {
      UserId = userId,
      PlanCode = "free",
      Status = SubscriptionStatus.Active,
      CurrentPeriodStartUtc = start,
      CurrentPeriodEndUtc = end,
      Provider = "internal"
    }, ct);
    await _db.SaveChangesAsync(ct);
  }

  public async Task<IReadOnlyList<SubscriptionPlan>> ListPlansAsync(CancellationToken ct = default)
    => await _db.SubscriptionPlans
      .AsNoTracking()
      .Where(x => x.IsActive)
      .OrderBy(x => x.SortOrder)
      .ToListAsync(ct);

  public async Task<SubscriptionSummary> GetSummaryAsync(CurrentUser actor, CancellationToken ct = default)
  {
    var user = await _db.Users.AsNoTracking().SingleAsync(x => x.Id == actor.UserId, ct);
    await EnsureFreeSubscriptionAsync(actor.UserId, ct);

    var planData = await GetPlanDataAsync(actor.UserId, user.Email, ct);
    var usage = await GetUsageAsync(actor.UserId, planData.Plan, planData.Subscription.CurrentPeriodStartUtc, planData.Subscription.CurrentPeriodEndUtc, ct);

    return ToSummary(planData.Plan, planData.Subscription, usage, planData.IsUnlimitedForTesting);
  }

  public async Task<bool> AssignPlanAsync(Guid userId, string planCode, int discountPercent, bool unlimitedTesting, CancellationToken ct = default)
  {
    var planExists = await _db.SubscriptionPlans.AnyAsync(x => x.Code == planCode && x.IsActive, ct);
    if (!planExists)
    {
      return false;
    }

    await EnsureFreeSubscriptionAsync(userId, ct);

    var subscription = await _db.UserSubscriptions.SingleAsync(x => x.UserId == userId, ct);
    var (start, end) = GetDefaultPeriod();
    subscription.PlanCode = planCode;
    subscription.DiscountPercent = Math.Clamp(discountPercent, 0, 100);
    subscription.IsTestingOverride = unlimitedTesting;
    subscription.Status = SubscriptionStatus.Active;
    subscription.CurrentPeriodStartUtc = start;
    subscription.CurrentPeriodEndUtc = end;
    subscription.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);
    return true;
  }

  public async Task<SubscriptionCheckResult> CheckQuestionQuotaAsync(CurrentUser actor, int requestedQuestions, CancellationToken ct = default)
  {
    var summary = await GetSummaryAsync(actor, ct);
    if (summary.IsUnlimitedForTesting)
    {
      return new SubscriptionCheckResult(true);
    }

    if (summary.Usage.QuestionsUsed + requestedQuestions > summary.Usage.QuestionLimit)
    {
      return new SubscriptionCheckResult(false, $"Question quota exceeded for plan '{summary.PlanName}'.");
    }

    return new SubscriptionCheckResult(true);
  }

  public async Task<SubscriptionCheckResult> CheckEssayQuotaAsync(CurrentUser actor, int requestedEssayGradings, CancellationToken ct = default)
  {
    var summary = await GetSummaryAsync(actor, ct);
    if (summary.IsUnlimitedForTesting)
    {
      return new SubscriptionCheckResult(true);
    }

    if (summary.Usage.EssayGradingsUsed + requestedEssayGradings > summary.Usage.EssayGradingsLimit)
    {
      return new SubscriptionCheckResult(false, $"Essay grading quota exceeded for plan '{summary.PlanName}'.");
    }

    return new SubscriptionCheckResult(true);
  }

  public async Task<SubscriptionCheckResult> CheckDocumentQuotaAsync(CurrentUser actor, int additionalDocs, int additionalProcessedPages, Guid? excludeLibraryId, CancellationToken ct = default)
  {
    var summary = await GetSummaryAsync(actor, ct);
    if (summary.IsUnlimitedForTesting)
    {
      return new SubscriptionCheckResult(true);
    }

    var currentDocCount = summary.Usage.DocumentsUsed;
    if (excludeLibraryId.HasValue)
    {
      var existingDoc = await _db.LibraryItems.AsNoTracking()
        .AnyAsync(x => x.Id == excludeLibraryId.Value && x.OwnerUserId == actor.UserId && !x.IsDeleted && x.LibraryItemType == LibraryItemType.Docs, ct);
      if (existingDoc)
      {
        currentDocCount = Math.Max(0, currentDocCount - 1);
      }
    }

    if (currentDocCount + additionalDocs > summary.Usage.DocumentLimit)
    {
      return new SubscriptionCheckResult(false, $"Document limit exceeded for plan '{summary.PlanName}'.");
    }

    if (summary.Usage.ProcessedPagesUsed + additionalProcessedPages > summary.Usage.ProcessedPagesLimit)
    {
      return new SubscriptionCheckResult(false, $"Processed page limit exceeded for plan '{summary.PlanName}'.");
    }

    return new SubscriptionCheckResult(true);
  }

  public async Task<SubscriptionCheckResult> CheckChatAccessAsync(CurrentUser actor, string requestedAccessTier, CancellationToken ct = default)
  {
    var summary = await GetSummaryAsync(actor, ct);
    if (summary.IsUnlimitedForTesting)
    {
      return new SubscriptionCheckResult(true);
    }

    if (!summary.AllowedChatTiers.Contains(requestedAccessTier, StringComparer.OrdinalIgnoreCase))
    {
      return new SubscriptionCheckResult(false, $"Plan '{summary.PlanName}' does not include chat tier '{requestedAccessTier}'.");
    }

    return new SubscriptionCheckResult(true);
  }

  private async Task<(SubscriptionPlan Plan, UserSubscription Subscription, bool IsUnlimitedForTesting)> GetPlanDataAsync(Guid userId, string email, CancellationToken ct)
  {
    var subscription = await _db.UserSubscriptions
      .AsTracking()
      .SingleAsync(x => x.UserId == userId, ct);

    if (subscription.CurrentPeriodEndUtc <= DateTimeOffset.UtcNow)
    {
      var (start, end) = GetDefaultPeriod();
      subscription.CurrentPeriodStartUtc = start;
      subscription.CurrentPeriodEndUtc = end;
      subscription.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _db.SaveChangesAsync(ct);
    }

    // If billing provider is Stripe and the subscription isn't active/trialing, treat it as Free
    // to avoid granting paid access during past-due/canceled/expired states.
    var effectivePlanCode = subscription.PlanCode;
    if (string.Equals(subscription.Provider, "stripe", StringComparison.OrdinalIgnoreCase) &&
        subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Trialing))
    {
      effectivePlanCode = "free";
    }

    var plan = await _db.SubscriptionPlans.AsNoTracking().SingleAsync(x => x.Code == effectivePlanCode, ct);
    var isUnlimited = subscription.IsTestingOverride ||
      (_environment.IsDevelopment() && _options.EnableDevelopmentUnlimitedAccess) ||
      _options.UnlimitedAccessEmails.Contains(email, StringComparer.OrdinalIgnoreCase);

    return (plan, subscription, isUnlimited);
  }

  private async Task<SubscriptionUsageSummary> GetUsageAsync(Guid userId, SubscriptionPlan plan, DateTimeOffset periodStartUtc, DateTimeOffset periodEndUtc, CancellationToken ct)
  {
    var relevantSignals = await _db.AdaptiveProgressSignals
      .AsNoTracking()
      .Where(x => x.OwnerUserId == userId && x.CreatedAtUtc >= periodStartUtc && x.CreatedAtUtc < periodEndUtc)
      .Select(x => new { x.Source, x.MetadataJson })
      .ToListAsync(ct);

    var questionsUsed = 0;
    var essayGradingsUsed = 0;

    foreach (var signal in relevantSignals)
    {
      if (string.IsNullOrWhiteSpace(signal.MetadataJson))
      {
        continue;
      }

      try
      {
        using var doc = JsonDocument.Parse(signal.MetadataJson);
        var root = doc.RootElement;
        if (signal.Source == AdaptiveSignalSource.QuestionGeneration && root.TryGetProperty("requestedQuestions", out var questionsNode))
        {
          questionsUsed += Math.Max(0, questionsNode.GetInt32());
        }

        if (signal.Source == AdaptiveSignalSource.AnswerVerification &&
            root.TryGetProperty("questionType", out var typeNode) &&
            string.Equals(typeNode.GetString(), "essay", StringComparison.OrdinalIgnoreCase))
        {
          essayGradingsUsed++;
        }
      }
      catch
      {
        // ignore malformed metadata
      }
    }

    var docs = await _db.LibraryItems
      .AsNoTracking()
      .Where(x => x.OwnerUserId == userId && !x.IsDeleted && x.LibraryItemType == LibraryItemType.Docs)
      .Select(x => new { x.Id, x.ProcessedPageCount, x.ContentProcessedAtUtc })
      .ToListAsync(ct);

    var documentsUsed = docs.Count;
    var processedPagesUsed = docs
      .Where(x => x.ContentProcessedAtUtc.HasValue && x.ContentProcessedAtUtc.Value >= periodStartUtc && x.ContentProcessedAtUtc.Value < periodEndUtc)
      .Sum(x => Math.Max(0, x.ProcessedPageCount));

    return new SubscriptionUsageSummary(
      questionsUsed,
      plan.MonthlyQuestionLimit,
      essayGradingsUsed,
      plan.MonthlyEssayLimit,
      documentsUsed,
      plan.DocumentLimit,
      processedPagesUsed,
      plan.MonthlyProcessedPageLimit);
  }

  private static SubscriptionSummary ToSummary(SubscriptionPlan plan, UserSubscription subscription, SubscriptionUsageSummary usage, bool isUnlimitedForTesting)
  {
    var discountPercent = Math.Clamp(subscription.DiscountPercent, 0, 100);
    var effectivePrice = plan.PriceUsdCents - ((plan.PriceUsdCents * discountPercent) / 100);
    var allowedChatTiers = JsonSerializer.Deserialize<string[]>(plan.AllowedChatTiersJson) ?? [];

    return new SubscriptionSummary(
      plan.Code,
      plan.Name,
      plan.PriceUsdCents,
      discountPercent,
      effectivePrice,
      subscription.Status.ToString(),
      plan.HasCompetitiveFeatures,
      plan.HasDeepAnalytics,
      allowedChatTiers,
      isUnlimitedForTesting,
      subscription.CurrentPeriodStartUtc,
      subscription.CurrentPeriodEndUtc,
      usage);
  }

  private static (DateTimeOffset Start, DateTimeOffset End) GetDefaultPeriod()
  {
    var now = DateTimeOffset.UtcNow;
    var start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
    return (start, start.AddMonths(1));
  }
}
