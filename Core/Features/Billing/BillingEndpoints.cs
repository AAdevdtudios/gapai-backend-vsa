using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Billing;

public sealed class CreateStripeCheckoutEndpoint(StripeBillingService billing) : Endpoint<CreateCheckoutRequest, CreateCheckoutResponse>
{
  private readonly StripeBillingService _billing = billing;

  public override void Configure()
  {
    Post("/billing/checkout");
    Roles("user", "admin");
    Tags("Billing");
  }

  public override async Task HandleAsync(CreateCheckoutRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _billing.CreateCheckoutAsync(actor, req.PlanCode ?? string.Empty, ct);
    if (!result.Success || result.Session is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message ?? "Failed creating Stripe checkout session.", ct: ct);
      return;
    }

    await Send.OkAsync(new CreateCheckoutResponse(result.Session.Id, result.Session.Url, req.PlanCode!.Trim().ToLowerInvariant()), ct);
  }
}

public sealed class CreateStripePortalEndpoint(StripeBillingService billing) : EndpointWithoutRequest
{
  private readonly StripeBillingService _billing = billing;

  public override void Configure()
  {
    Post("/billing/portal");
    Roles("user", "admin");
    Tags("Billing");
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

    var result = await _billing.CreatePortalAsync(actor, ct);
    if (!result.Success || result.Session is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(new { url = result.Session.Url, sessionId = result.Session.Id }, ct);
  }
}

public sealed class StripeWebhookEndpoint(StripeBillingService billing, ILogger<StripeWebhookEndpoint> logger) : EndpointWithoutRequest
{
  private readonly StripeBillingService _billing = billing;
  private readonly ILogger<StripeWebhookEndpoint> _logger = logger;

  public override void Configure()
  {
    Post("/billing/webhook");
    AllowAnonymous();
    Tags("Billing");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var signature = HttpContext.Request.Headers["Stripe-Signature"].ToString();
    if (string.IsNullOrWhiteSpace(signature))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync("Missing Stripe-Signature header.", ct: ct);
      return;
    }

    // Stripe requires using the exact raw body string for signature verification.
    HttpContext.Request.EnableBuffering();
    string payload;
    using (var reader = new StreamReader(HttpContext.Request.Body, leaveOpen: true))
    {
      payload = await reader.ReadToEndAsync(ct);
      HttpContext.Request.Body.Position = 0;
    }
    payload ??= string.Empty;

    _logger.LogInformation("Stripe webhook received. bytes={Bytes}", payload?.Length ?? 0);

    var result = await _billing.HandleWebhookAsync(payload ?? string.Empty, signature, ct);
    if (!result.Success)
    {
      // Return 4xx for permanent issues (bad signature/payload). Return 5xx for transient processing failures
      // so Stripe will retry delivery.
      var msg = result.Message ?? string.Empty;
      var isPermanent =
        msg.StartsWith("Invalid Stripe webhook signature", StringComparison.OrdinalIgnoreCase)
        || msg.StartsWith("Invalid Stripe webhook payload", StringComparison.OrdinalIgnoreCase)
        || msg.StartsWith("Missing Stripe-Signature", StringComparison.OrdinalIgnoreCase);

      HttpContext.Response.StatusCode = isPermanent
        ? StatusCodes.Status400BadRequest
        : StatusCodes.Status500InternalServerError;
      await HttpContext.WriteErrorAsync(msg, ct: ct);
      return;
    }

    await Send.OkAsync(new { received = true }, ct);
  }
}

public sealed class CreateCheckoutRequest
{
  public string? PlanCode { get; init; }
}

public sealed record CreateCheckoutResponse(string SessionId, string Url, string PlanCode);

public sealed class CreateCheckoutValidator : Validator<CreateCheckoutRequest>
{
  public CreateCheckoutValidator()
  {
    RuleFor(x => x.PlanCode)
      .NotEmpty()
      .Must(x => x is "basic" or "pro")
      .WithMessage("PlanCode must be 'basic' or 'pro'.");
  }
}
