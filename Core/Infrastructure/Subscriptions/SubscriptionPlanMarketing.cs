namespace Core.Infrastructure.Subscriptions;

public static class SubscriptionPlanMarketing
{
  public static IReadOnlyList<string> ParseCsv(string? csv)
  {
    if (string.IsNullOrWhiteSpace(csv))
    {
      return [];
    }

    return csv
      .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(x => x.Trim())
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();
  }

  public static string NormalizeCsv(string? csv, int maxItems = 12, int maxItemLength = 80)
  {
    var items = ParseCsv(csv)
      .Select(x => x.Length > maxItemLength ? x[..maxItemLength] : x)
      .Take(Math.Max(1, maxItems))
      .ToList();

    return string.Join(", ", items);
  }
}

