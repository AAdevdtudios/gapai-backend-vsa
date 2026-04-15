using System.Security.Cryptography;
using System.Text;

namespace Core.Infrastructure.Subscriptions;

public static class StripeWebhookVerifier
{
  // Verifies Stripe signature header:
  // Stripe-Signature: t=timestamp,v1=signature[,v0=...]
  public static bool Verify(string payload, string signatureHeader, string webhookSecret, int toleranceSeconds, DateTimeOffset nowUtc)
  {
    if (string.IsNullOrWhiteSpace(signatureHeader) || string.IsNullOrWhiteSpace(webhookSecret))
    {
      return false;
    }

    var timestamp = 0L;
    var signatures = new List<string>();

    var parts = signatureHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var part in parts)
    {
      var kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
      if (kv.Length != 2) continue;
      if (kv[0] == "t" && long.TryParse(kv[1], out var t)) timestamp = t;
      if (kv[0] == "v1") signatures.Add(kv[1]);
    }

    if (timestamp <= 0 || signatures.Count == 0)
    {
      return false;
    }

    var ts = DateTimeOffset.FromUnixTimeSeconds(timestamp);
    if (Math.Abs((nowUtc - ts).TotalSeconds) > Math.Max(30, toleranceSeconds))
    {
      return false;
    }

    var signedPayload = $"{timestamp}.{payload}";
    var expected = ComputeHmacSha256Hex(webhookSecret, signedPayload);
    return signatures.Any(sig => SecureEquals(expected, sig));
  }

  private static string ComputeHmacSha256Hex(string secret, string payload)
  {
    using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
    var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
    var sb = new StringBuilder(hash.Length * 2);
    foreach (var b in hash)
    {
      sb.Append(b.ToString("x2"));
    }
    return sb.ToString();
  }

  // Constant-time compare for hex strings.
  private static bool SecureEquals(string a, string b)
  {
    if (a.Length != b.Length) return false;
    var diff = 0;
    for (var i = 0; i < a.Length; i++)
    {
      diff |= a[i] ^ b[i];
    }
    return diff == 0;
  }
}

