using System.Text.Json;
using Core.Domain.Entities.Subscriptions;
using Core.Infrastructure.Analytics;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Core.Infrastructure.Subscriptions;

public sealed class StripeBillingService(
  AppDbContext db,
  StripeOptions stripe,
  StripeApiClient stripeApi,
  ActivityLogService activityLogService,
  ILogger<StripeBillingService> logger)
{
  private readonly AppDbContext _db = db;
  private readonly StripeOptions _stripe = stripe;
  private readonly StripeApiClient _stripeApi = stripeApi;
  private readonly ActivityLogService _activityLogService = activityLogService;
  private readonly ILogger<StripeBillingService> _logger = logger;

  public bool IsEnabled => _stripe.Enabled && !string.IsNullOrWhiteSpace(_stripe.SecretKey);

  public async Task<(bool Success, string Message, StripeCheckoutSession? Session)> CreateCheckoutAsync(CurrentUser actor, string planCode, CancellationToken ct)
  {
    if (!IsEnabled)
    {
      return (false, "Stripe is not enabled.", null);
    }

    planCode = (planCode ?? string.Empty).Trim().ToLowerInvariant();
    var priceId = planCode switch
    {
      "basic" => _stripe.BasicPriceId,
      "pro" => _stripe.ProPriceId,
      _ => string.Empty
    };

    if (string.IsNullOrWhiteSpace(priceId))
    {
      return (false, "Invalid plan code for checkout.", null);
    }

    // Stripe Checkout expects a Price ID (price_...), not a Product ID (prod_...).
    var normalized = priceId.Trim();
    if (normalized.StartsWith("prod_", StringComparison.OrdinalIgnoreCase))
    {
      return (false, "Stripe configuration error: expected a Price ID (price_...), but got a Product ID (prod_...). Set STRIPE_PRICE_ID_BASIC/PRO to the recurring price id from Stripe.", null);
    }
    if (!normalized.StartsWith("price_", StringComparison.OrdinalIgnoreCase))
    {
      return (false, "Stripe configuration error: STRIPE_PRICE_ID_BASIC/PRO must be a Price ID starting with price_.", null);
    }

    if (string.IsNullOrWhiteSpace(_stripe.SuccessUrl) || string.IsNullOrWhiteSpace(_stripe.CancelUrl))
    {
      return (false, "Stripe success/cancel URLs are not configured.", null);
    }

    // Ensure subscription row exists.
    var subscription = await _db.UserSubscriptions.SingleOrDefaultAsync(x => x.UserId == actor.UserId, ct);
    if (subscription is null)
    {
      var now = DateTimeOffset.UtcNow;
      subscription = new UserSubscription
      {
        UserId = actor.UserId,
        PlanCode = "free",
        Status = SubscriptionStatus.Active,
        Provider = "internal",
        CurrentPeriodStartUtc = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero),
        CurrentPeriodEndUtc = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1),
        UpdatedAtUtc = now
      };
      await _db.UserSubscriptions.AddAsync(subscription, ct);
      await _db.SaveChangesAsync(ct);
    }

    // Ensure Stripe customer exists for this user.
    try
    {
      if (!string.Equals(subscription.Provider, "stripe", StringComparison.OrdinalIgnoreCase) ||
          string.IsNullOrWhiteSpace(subscription.ProviderCustomerId))
      {
        var user = await _db.Users.AsNoTracking().SingleAsync(x => x.Id == actor.UserId, ct);
        var customer = await _stripeApi.CreateCustomerAsync(user.Email, user.DisplayName, actor.UserId.ToString("D"), ct);

        subscription.Provider = "stripe";
        subscription.ProviderCustomerId = customer.Id;
        subscription.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
      }
    }
    catch (StripeApiClient.StripeApiException ex)
    {
      return (false, ex.Message, null);
    }
    catch
    {
      return (false, "Failed creating Stripe customer.", null);
    }

    StripeCheckoutSession session;
    try
    {
      session = await _stripeApi.CreateCheckoutSessionAsync(
        subscription.ProviderCustomerId,
        priceId,
        _stripe.SuccessUrl,
        _stripe.CancelUrl,
        actor.UserId.ToString("D"),
        planCode,
        ct);
    }
    catch (StripeApiClient.StripeApiException ex)
    {
      return (false, ex.Message, null);
    }
    catch
    {
      return (false, "Failed creating Stripe checkout session.", null);
    }

    if (string.IsNullOrWhiteSpace(session.Url))
    {
      return (false, "Stripe checkout session did not return a URL.", null);
    }

    await _activityLogService.LogAsync(
      actor.UserId,
      "billing-checkout-started",
      "Started subscription checkout",
      $"plan={planCode}",
      ct: ct);

    return (true, "OK", session);
  }

  public async Task<(bool Success, string Message, StripePortalSession? Session)> CreatePortalAsync(CurrentUser actor, CancellationToken ct)
  {
    if (!IsEnabled)
    {
      return (false, "Stripe is not enabled.", null);
    }

    if (string.IsNullOrWhiteSpace(_stripe.PortalReturnUrl))
    {
      return (false, "Stripe portal return URL is not configured.", null);
    }

    var sub = await _db.UserSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == actor.UserId, ct);
    if (sub is null || !string.Equals(sub.Provider, "stripe", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(sub.ProviderCustomerId))
    {
      return (false, "No Stripe customer found for this user yet.", null);
    }

    var session = await _stripeApi.CreatePortalSessionAsync(sub.ProviderCustomerId, _stripe.PortalReturnUrl, ct);
    if (string.IsNullOrWhiteSpace(session.Url))
    {
      return (false, "Stripe portal session did not return a URL.", null);
    }

    await _activityLogService.LogAsync(
      actor.UserId,
      "billing-portal-opened",
      "Opened billing portal",
      "stripe",
      ct: ct);

    return (true, "OK", session);
  }

  public async Task<(bool Success, string Message)> HandleWebhookAsync(string payload, string signatureHeader, CancellationToken ct)
  {
    if (!_stripe.Enabled)
    {
      return (false, "Stripe is not enabled.");
    }

    var ok = StripeWebhookVerifier.Verify(payload, signatureHeader, _stripe.WebhookSecret, _stripe.WebhookToleranceSeconds, DateTimeOffset.UtcNow);
    if (!ok)
    {
      _logger.LogWarning("Stripe webhook signature verification failed. Check STRIPE_WEBHOOK_SECRET matches the current webhook signing secret (stripe listen prints a new whsec_ each run).");
      return (false, "Invalid Stripe webhook signature.");
    }

    using var doc = JsonDocument.Parse(payload);
    var root = doc.RootElement;

    var eventId = root.TryGetProperty("id", out var idNode) ? idNode.GetString() ?? string.Empty : string.Empty;
    if (string.IsNullOrWhiteSpace(eventId))
    {
      return (false, "Invalid Stripe webhook payload.");
    }

    var type = root.TryGetProperty("type", out var typeNode) ? typeNode.GetString() ?? string.Empty : string.Empty;
    if (string.IsNullOrWhiteSpace(type))
    {
      return (false, "Invalid Stripe webhook payload.");
    }

    if (!root.TryGetProperty("data", out var dataNode) || !dataNode.TryGetProperty("object", out var objNode))
    {
      return (false, "Invalid Stripe webhook payload.");
    }

    // Idempotency: Stripe can retry and deliver duplicate events. Record event ids and skip repeats.
    var now = DateTimeOffset.UtcNow;
    StripeWebhookReceipt? receipt = null;
    try
    {
      receipt = await _db.StripeWebhookReceipts.SingleOrDefaultAsync(x => x.EventId == eventId, ct);
      if (receipt is not null)
      {
        var status = (receipt.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (status is "succeeded" or "processing")
        {
          return (true, "OK");
        }

        // status=failed => allow retry (set back to processing)
        receipt.EventType = type;
        receipt.Status = "processing";
        receipt.Error = string.Empty;
        receipt.ReceivedAtUtc = now;
        receipt.ProcessedAtUtc = null;
        await _db.SaveChangesAsync(ct);
      }
      else
      {
        receipt = new StripeWebhookReceipt
        {
          EventId = eventId,
          EventType = type,
          Status = "processing",
          ReceivedAtUtc = now
        };
        await _db.StripeWebhookReceipts.AddAsync(receipt, ct);
        await _db.SaveChangesAsync(ct);
      }
    }
    catch (DbUpdateException)
    {
      // Another instance likely recorded this event already.
      return (true, "OK");
    }

    try
    {
      switch (type)
      {
        case "checkout.session.completed":
          await HandleCheckoutCompletedAsync(objNode, ct);
          break;
        case "customer.subscription.created":
        case "customer.subscription.updated":
          await HandleSubscriptionUpsertAsync(objNode, ct);
          break;
        case "invoice.paid":
        case "invoice.payment_succeeded":
        case "invoice_payment.paid": // Some UIs/versions display this variant; accept defensively.
          await HandleInvoicePaidAsync(objNode, ct);
          break;
        case "customer.subscription.deleted":
          await HandleSubscriptionDeletedAsync(objNode, ct);
          break;
        default:
          // Accept unhandled event types without failing the webhook.
          break;
      }

      if (receipt is not null)
      {
        receipt.Status = "succeeded";
        receipt.ProcessedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
      }

      return (true, "OK");
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Stripe webhook processing failed. eventId={EventId} type={Type}", eventId, type);
      try
      {
        if (receipt is not null)
        {
          receipt.Status = "failed";
          receipt.ProcessedAtUtc = DateTimeOffset.UtcNow;
          receipt.Error = (ex.Message ?? string.Empty).Trim();
          if (receipt.Error.Length > 900) receipt.Error = receipt.Error[..900];
          await _db.SaveChangesAsync(ct);
        }
      }
      catch
      {
        // ignore receipt update failures
      }

      return (false, "Stripe webhook processing failed.");
    }

    // unreachable
  }

  private async Task HandleCheckoutCompletedAsync(JsonElement session, CancellationToken ct)
  {
    // checkout.session.completed contains:
    // - client_reference_id (we set to userId)
    // - customer (id)
    // - subscription (id)
    // - metadata.planCode
    var userId = ParseGuid(session, "client_reference_id");
    if (userId == Guid.Empty)
    {
      userId = ParseGuidFromMetadata(session, "userId");
    }

    var customerId = GetString(session, "customer");
    var subscriptionId = GetString(session, "subscription");
    var planCode = GetStringFromMetadata(session, "planCode");

    if (userId == Guid.Empty || string.IsNullOrWhiteSpace(customerId) || string.IsNullOrWhiteSpace(subscriptionId) || string.IsNullOrWhiteSpace(planCode))
    {
      _logger.LogInformation("Stripe checkout.session.completed missing required fields.");
      return;
    }

    await UpsertUserSubscriptionAsync(userId, customerId, subscriptionId, planCode, status: SubscriptionStatus.Active, periodStartUtc: null, periodEndUtc: null, ct);
  }

  private async Task HandleSubscriptionUpsertAsync(JsonElement sub, CancellationToken ct)
  {
    var customerId = GetString(sub, "customer");
    var subscriptionId = GetString(sub, "id");
    var stripeStatus = GetString(sub, "status");
    var planCode = GetStringFromMetadata(sub, "planCode");

    if (string.IsNullOrWhiteSpace(customerId) || string.IsNullOrWhiteSpace(subscriptionId))
    {
      return;
    }

    var userSub = await _db.UserSubscriptions.SingleOrDefaultAsync(x =>
      x.Provider == "stripe" && x.ProviderCustomerId == customerId, ct);

    if (userSub is null)
    {
      // Fallback: if metadata has userId, create row.
      var userId = ParseGuidFromMetadata(sub, "userId");
      if (userId == Guid.Empty)
      {
        return;
      }

      userSub = new UserSubscription { UserId = userId };
      await _db.UserSubscriptions.AddAsync(userSub, ct);
    }

    // Some Stripe events may omit subscription metadata; infer plan from price id when possible.
    if (string.IsNullOrWhiteSpace(planCode))
    {
      var priceId = TryGetPriceIdFromSubscription(sub);
      var inferred = InferPlanCodeFromPriceId(priceId);
      if (!string.IsNullOrWhiteSpace(inferred))
      {
        planCode = inferred!;
      }
    }

    // If planCode missing on subscription update, keep what we already have.
    if (string.IsNullOrWhiteSpace(planCode))
    {
      planCode = userSub.PlanCode;
    }

    var status = MapStripeStatus(stripeStatus);
    var periodStartUtc = ParseUnixTime(sub, "current_period_start");
    var periodEndUtc = ParseUnixTime(sub, "current_period_end");

    await UpsertUserSubscriptionAsync(userSub.UserId, customerId, subscriptionId, planCode, status, periodStartUtc, periodEndUtc, ct);
  }

  private async Task HandleInvoicePaidAsync(JsonElement invoice, CancellationToken ct)
  {
    var customerId = GetString(invoice, "customer");
    var subscriptionId = GetString(invoice, "subscription");
    if (string.IsNullOrWhiteSpace(customerId) || string.IsNullOrWhiteSpace(subscriptionId))
    {
      return;
    }

    var userSub = await _db.UserSubscriptions.SingleOrDefaultAsync(x =>
      x.Provider == "stripe" && x.ProviderCustomerId == customerId, ct);
    if (userSub is null)
    {
      return;
    }

    var priceId = TryGetPriceIdFromInvoice(invoice);
    var inferred = InferPlanCodeFromPriceId(priceId);
    var planCode = !string.IsNullOrWhiteSpace(inferred) ? inferred! : userSub.PlanCode;

    await UpsertUserSubscriptionAsync(userSub.UserId, customerId, subscriptionId, planCode, SubscriptionStatus.Active, periodStartUtc: null, periodEndUtc: null, ct);
  }

  private string? InferPlanCodeFromPriceId(string? priceId)
  {
    if (string.IsNullOrWhiteSpace(priceId))
    {
      return null;
    }

    if (!string.IsNullOrWhiteSpace(_stripe.BasicPriceId) &&
        string.Equals(priceId.Trim(), _stripe.BasicPriceId.Trim(), StringComparison.OrdinalIgnoreCase))
    {
      return "basic";
    }

    if (!string.IsNullOrWhiteSpace(_stripe.ProPriceId) &&
        string.Equals(priceId.Trim(), _stripe.ProPriceId.Trim(), StringComparison.OrdinalIgnoreCase))
    {
      return "pro";
    }

    return null;
  }

  private static string? TryGetPriceIdFromSubscription(JsonElement sub)
  {
    // Prefer subscription items[0].price.id (modern) then items[0].plan.id (legacy).
    if (sub.TryGetProperty("items", out var items) &&
        items.ValueKind == JsonValueKind.Object &&
        items.TryGetProperty("data", out var data) &&
        data.ValueKind == JsonValueKind.Array &&
        data.GetArrayLength() > 0)
    {
      var item0 = data[0];

      if (item0.ValueKind == JsonValueKind.Object &&
          item0.TryGetProperty("price", out var price) &&
          price.ValueKind == JsonValueKind.Object &&
          price.TryGetProperty("id", out var pid))
      {
        var s = pid.GetString();
        if (!string.IsNullOrWhiteSpace(s)) return s;
      }

      if (item0.ValueKind == JsonValueKind.Object &&
          item0.TryGetProperty("plan", out var plan) &&
          plan.ValueKind == JsonValueKind.Object &&
          plan.TryGetProperty("id", out var legacyId))
      {
        var s = legacyId.GetString();
        if (!string.IsNullOrWhiteSpace(s)) return s;
      }
    }

    if (sub.TryGetProperty("plan", out var topPlan) &&
        topPlan.ValueKind == JsonValueKind.Object &&
        topPlan.TryGetProperty("id", out var topId))
    {
      var s = topId.GetString();
      if (!string.IsNullOrWhiteSpace(s)) return s;
    }

    return null;
  }

  private static string? TryGetPriceIdFromInvoice(JsonElement invoice)
  {
    // invoice.lines.data[0].price.id (modern) then .plan.id (legacy)
    if (invoice.TryGetProperty("lines", out var lines) &&
        lines.ValueKind == JsonValueKind.Object &&
        lines.TryGetProperty("data", out var data) &&
        data.ValueKind == JsonValueKind.Array &&
        data.GetArrayLength() > 0)
    {
      var line0 = data[0];
      if (line0.ValueKind == JsonValueKind.Object &&
          line0.TryGetProperty("price", out var price) &&
          price.ValueKind == JsonValueKind.Object &&
          price.TryGetProperty("id", out var pid))
      {
        var s = pid.GetString();
        if (!string.IsNullOrWhiteSpace(s)) return s;
      }

      if (line0.ValueKind == JsonValueKind.Object &&
          line0.TryGetProperty("plan", out var plan) &&
          plan.ValueKind == JsonValueKind.Object &&
          plan.TryGetProperty("id", out var legacyId))
      {
        var s = legacyId.GetString();
        if (!string.IsNullOrWhiteSpace(s)) return s;
      }
    }

    return null;
  }

  private async Task HandleSubscriptionDeletedAsync(JsonElement sub, CancellationToken ct)
  {
    var customerId = GetString(sub, "customer");
    var subscriptionId = GetString(sub, "id");

    if (string.IsNullOrWhiteSpace(customerId) || string.IsNullOrWhiteSpace(subscriptionId))
    {
      return;
    }

    var userSub = await _db.UserSubscriptions.SingleOrDefaultAsync(x =>
      x.Provider == "stripe" && x.ProviderCustomerId == customerId, ct);
    if (userSub is null)
    {
      return;
    }

    userSub.Status = SubscriptionStatus.Canceled;
    userSub.PlanCode = "free";
    userSub.ProviderSubscriptionId = subscriptionId;
    userSub.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);
  }

  private async Task UpsertUserSubscriptionAsync(
    Guid userId,
    string customerId,
    string subscriptionId,
    string planCode,
    SubscriptionStatus status,
    DateTimeOffset? periodStartUtc,
    DateTimeOffset? periodEndUtc,
    CancellationToken ct)
  {
    await _db.Database.BeginTransactionAsync(ct);

    var userSub = await _db.UserSubscriptions.SingleOrDefaultAsync(x => x.UserId == userId, ct);
    if (userSub is null)
    {
      userSub = new UserSubscription { UserId = userId };
      await _db.UserSubscriptions.AddAsync(userSub, ct);
    }

    userSub.Provider = "stripe";
    userSub.ProviderCustomerId = customerId;
    userSub.ProviderSubscriptionId = subscriptionId;
    userSub.PlanCode = planCode.Trim().ToLowerInvariant();
    userSub.Status = status;
    if (periodStartUtc.HasValue) userSub.CurrentPeriodStartUtc = periodStartUtc.Value;
    if (periodEndUtc.HasValue) userSub.CurrentPeriodEndUtc = periodEndUtc.Value;
    userSub.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    await _db.Database.CommitTransactionAsync(ct);
  }

  private static SubscriptionStatus MapStripeStatus(string stripeStatus)
    => stripeStatus?.ToLowerInvariant() switch
    {
      "trialing" => SubscriptionStatus.Trialing,
      "active" => SubscriptionStatus.Active,
      "past_due" => SubscriptionStatus.PastDue,
      "unpaid" => SubscriptionStatus.PastDue,
      "canceled" => SubscriptionStatus.Canceled,
      "incomplete_expired" => SubscriptionStatus.Expired,
      "incomplete" => SubscriptionStatus.Expired,
      _ => SubscriptionStatus.Active
    };

  private static string GetString(JsonElement obj, string prop)
    => obj.TryGetProperty(prop, out var n) ? n.GetString() ?? string.Empty : string.Empty;

  private static Guid ParseGuid(JsonElement obj, string prop)
    => Guid.TryParse(GetString(obj, prop), out var g) ? g : Guid.Empty;

  private static Guid ParseGuidFromMetadata(JsonElement obj, string key)
  {
    if (!obj.TryGetProperty("metadata", out var meta) || meta.ValueKind != JsonValueKind.Object)
    {
      return Guid.Empty;
    }

    foreach (var p in meta.EnumerateObject())
    {
      if (!string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) continue;
      return Guid.TryParse(p.Value.GetString(), out var g) ? g : Guid.Empty;
    }
    return Guid.Empty;
  }

  private static string GetStringFromMetadata(JsonElement obj, string key)
  {
    if (!obj.TryGetProperty("metadata", out var meta) || meta.ValueKind != JsonValueKind.Object)
    {
      return string.Empty;
    }

    foreach (var p in meta.EnumerateObject())
    {
      if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase))
      {
        return p.Value.GetString() ?? string.Empty;
      }
    }

    return string.Empty;
  }

  private static DateTimeOffset? ParseUnixTime(JsonElement obj, string prop)
  {
    if (!obj.TryGetProperty(prop, out var node)) return null;
    if (node.ValueKind == JsonValueKind.Number && node.TryGetInt64(out var seconds) && seconds > 0)
    {
      return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }
    return null;
  }
}
