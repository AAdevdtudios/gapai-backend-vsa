using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Core.Infrastructure.Subscriptions;

// Minimal Stripe API client using form-encoded requests (avoids extra NuGet dependencies).
public sealed class StripeApiClient(HttpClient http, StripeOptions options)
{
  private readonly HttpClient _http = http;
  private readonly StripeOptions _options = options;

  public sealed class StripeApiException(string message) : Exception(message);

  public async Task<StripeCustomer> CreateCustomerAsync(string email, string name, string userId, CancellationToken ct)
  {
    var form = new Dictionary<string, string>
    {
      ["email"] = email,
      ["name"] = name,
      ["metadata[userId]"] = userId
    };

    var json = await PostFormAsync("/v1/customers", form, ct);
    return new StripeCustomer(
      Id: json.GetProperty("id").GetString() ?? string.Empty,
      Email: json.TryGetProperty("email", out var e) ? e.GetString() ?? string.Empty : string.Empty);
  }

  public async Task<StripeCheckoutSession> CreateCheckoutSessionAsync(
    string customerId,
    string priceId,
    string successUrl,
    string cancelUrl,
    string clientReferenceId,
    string planCode,
    CancellationToken ct)
  {
    var form = new Dictionary<string, string>
    {
      ["mode"] = "subscription",
      // Checkout Sessions does not support automatic_payment_methods (that is for PaymentIntents).
      // Be explicit so this works across Stripe API versions/accounts.
      ["payment_method_types[0]"] = "card",
      ["customer"] = customerId,
      ["client_reference_id"] = clientReferenceId,
      ["success_url"] = successUrl,
      ["cancel_url"] = cancelUrl,
      ["line_items[0][price]"] = priceId,
      ["line_items[0][quantity]"] = "1",
      // Allow promo codes configured in Stripe Coupons/Promotion Codes.
      ["allow_promotion_codes"] = "true",
      ["subscription_data[metadata][planCode]"] = planCode,
      ["metadata[planCode]"] = planCode,
      ["metadata[userId]"] = clientReferenceId
    };

    var json = await PostFormAsync("/v1/checkout/sessions", form, ct);
    return new StripeCheckoutSession(
      Id: json.GetProperty("id").GetString() ?? string.Empty,
      Url: json.TryGetProperty("url", out var url) ? url.GetString() ?? string.Empty : string.Empty,
      CustomerId: json.TryGetProperty("customer", out var c) ? c.GetString() ?? string.Empty : string.Empty,
      SubscriptionId: json.TryGetProperty("subscription", out var s) ? s.GetString() ?? string.Empty : string.Empty);
  }

  public async Task<StripePortalSession> CreatePortalSessionAsync(string customerId, string returnUrl, CancellationToken ct)
  {
    var form = new Dictionary<string, string>
    {
      ["customer"] = customerId,
      ["return_url"] = returnUrl
    };

    var json = await PostFormAsync("/v1/billing_portal/sessions", form, ct);
    return new StripePortalSession(
      Id: json.GetProperty("id").GetString() ?? string.Empty,
      Url: json.TryGetProperty("url", out var url) ? url.GetString() ?? string.Empty : string.Empty);
  }

  private async Task<JsonElement> PostFormAsync(string path, Dictionary<string, string> form, CancellationToken ct)
  {
    if (string.IsNullOrWhiteSpace(_options.SecretKey))
    {
      throw new InvalidOperationException("Stripe secret key is not configured.");
    }

    using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.stripe.com" + path);
    req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
      Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.SecretKey}:")));
    req.Headers.Add("Stripe-Version", "2024-06-20");
    req.Content = new FormUrlEncodedContent(form);

    using var res = await _http.SendAsync(req, ct);
    var body = await res.Content.ReadAsStringAsync(ct);

    if (!res.IsSuccessStatusCode)
    {
      throw new StripeApiException(ToSafeStripeError(body, (int)res.StatusCode));
    }

    using var doc = JsonDocument.Parse(body);
    return doc.RootElement.Clone();
  }

  private static string ToSafeStripeError(string body, int statusCode)
  {
    try
    {
      using var doc = JsonDocument.Parse(body);
      if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
      {
        var message = err.TryGetProperty("message", out var m) ? m.GetString() : null;
        var param = err.TryGetProperty("param", out var p) ? p.GetString() : null;
        var code = err.TryGetProperty("code", out var c) ? c.GetString() : null;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(message)) parts.Add(message!.Trim());
        if (!string.IsNullOrWhiteSpace(param)) parts.Add($"param={param}");
        if (!string.IsNullOrWhiteSpace(code)) parts.Add($"code={code}");

        if (parts.Count > 0)
        {
          return $"Stripe API error ({statusCode}): {string.Join(" | ", parts)}";
        }
      }
    }
    catch
    {
      // ignore parse failures
    }

    return $"Stripe API request failed ({statusCode}). Check your Stripe configuration (prices/keys/urls).";
  }
}

public sealed record StripeCustomer(string Id, string Email);
public sealed record StripeCheckoutSession(string Id, string Url, string CustomerId, string SubscriptionId);
public sealed record StripePortalSession(string Id, string Url);
