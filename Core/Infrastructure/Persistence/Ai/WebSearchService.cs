using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class WebSearchService(IHttpClientFactory httpClientFactory, ILogger<WebSearchService> logger)
{
  private static readonly Regex DuckResultRegex = new(
    "<a[^>]*class=\"[^\"]*result__a[^\"]*\"[^>]*href=\"(?<href>[^\"]+)\"[^>]*>(?<title>.*?)</a>",
    RegexOptions.IgnoreCase | RegexOptions.Compiled);
  private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
  private readonly ILogger<WebSearchService> _logger = logger;

  public async Task<IReadOnlyList<WebSearchResult>> SearchAsync(string query, int maxResults, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(query) || maxResults <= 0)
    {
      return Array.Empty<WebSearchResult>();
    }

    try
    {
      var client = _httpClientFactory.CreateClient();
      client.Timeout = TimeSpan.FromSeconds(8);
      client.DefaultRequestHeaders.UserAgent.ParseAdd("GapAiBot/1.0");

      var url = $"https://api.duckduckgo.com/?q={Uri.EscapeDataString(query)}&format=json&no_html=1&skip_disambig=1";
      using var response = await client.GetAsync(url, ct);
      if (!response.IsSuccessStatusCode)
      {
        return Array.Empty<WebSearchResult>();
      }

      var payload = await response.Content.ReadFromJsonAsync<DuckDuckGoResponse>(cancellationToken: ct);
      if (payload is null)
      {
        return Array.Empty<WebSearchResult>();
      }

      var results = new List<WebSearchResult>(maxResults);

      if (!string.IsNullOrWhiteSpace(payload.AbstractText) && !string.IsNullOrWhiteSpace(payload.AbstractUrl))
      {
        results.Add(new WebSearchResult(
          payload.Heading ?? "DuckDuckGo Summary",
          payload.AbstractUrl,
          payload.AbstractText));
      }

      FlattenRelatedTopics(payload.RelatedTopics, results, maxResults);

      var primary = results
        .Where(x => !string.IsNullOrWhiteSpace(x.Url))
        .Take(maxResults)
        .ToList();
      if (primary.Count >= maxResults)
      {
        return primary;
      }

      var htmlFallback = await SearchDuckDuckGoHtmlAsync(query, maxResults, ct);
      var wikipediaFallback = primary.Count + htmlFallback.Count < maxResults
        ? await SearchWikipediaAsync(query, maxResults, ct)
        : Array.Empty<WebSearchResult>();
      var merged = primary
        .Concat(htmlFallback)
        .Concat(wikipediaFallback)
        .GroupBy(x => NormalizeUrl(x.Url))
        .Select(group => group.First())
        .Where(x => !string.IsNullOrWhiteSpace(x.Url))
        .Take(maxResults)
        .ToList();

      return merged;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Web search failed for query");
      var fallback = await SearchDuckDuckGoHtmlAsync(query, maxResults, ct);
      if (fallback.Count >= maxResults)
      {
        return fallback;
      }

      var wikipediaFallback = await SearchWikipediaAsync(query, maxResults, ct);
      return fallback
        .Concat(wikipediaFallback)
        .GroupBy(x => NormalizeUrl(x.Url))
        .Select(group => group.First())
        .Where(x => !string.IsNullOrWhiteSpace(x.Url))
        .Take(maxResults)
        .ToList();
    }
  }

  private async Task<IReadOnlyList<WebSearchResult>> SearchWikipediaAsync(string query, int maxResults, CancellationToken ct)
  {
    try
    {
      var client = _httpClientFactory.CreateClient();
      client.Timeout = TimeSpan.FromSeconds(8);
      client.DefaultRequestHeaders.UserAgent.ParseAdd("GapAiBot/1.0");

      var url =
        "https://en.wikipedia.org/w/api.php?action=query&list=search&srprop=snippet&utf8=1&format=json&srlimit=" +
        Math.Max(1, maxResults) +
        "&srsearch=" + Uri.EscapeDataString(query);

      using var response = await client.GetAsync(url, ct);
      if (!response.IsSuccessStatusCode)
      {
        return Array.Empty<WebSearchResult>();
      }

      var payload = await response.Content.ReadFromJsonAsync<WikipediaSearchResponse>(cancellationToken: ct);
      var items = payload?.Query?.Search;
      if (items is null || items.Length == 0)
      {
        return Array.Empty<WebSearchResult>();
      }

      return items
        .Where(x => !string.IsNullOrWhiteSpace(x.Title))
        .Select(x =>
        {
          var title = x.Title!.Trim();
          var articleUrl = "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_'));
          var snippet = StripTags(WebUtility.HtmlDecode(x.Snippet ?? string.Empty)).Trim();
          return new WebSearchResult(title, articleUrl, string.IsNullOrWhiteSpace(snippet) ? title : snippet);
        })
        .GroupBy(x => NormalizeUrl(x.Url))
        .Select(group => group.First())
        .Take(maxResults)
        .ToList();
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Wikipedia fallback search failed for query");
      return Array.Empty<WebSearchResult>();
    }
  }

  private async Task<IReadOnlyList<WebSearchResult>> SearchDuckDuckGoHtmlAsync(string query, int maxResults, CancellationToken ct)
  {
    try
    {
      var client = _httpClientFactory.CreateClient();
      client.Timeout = TimeSpan.FromSeconds(8);
      client.DefaultRequestHeaders.UserAgent.ParseAdd("GapAiBot/1.0");

      var url = $"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(query)}";
      using var response = await client.GetAsync(url, ct);
      if (!response.IsSuccessStatusCode)
      {
        return Array.Empty<WebSearchResult>();
      }

      var html = await response.Content.ReadAsStringAsync(ct);
      if (string.IsNullOrWhiteSpace(html))
      {
        return Array.Empty<WebSearchResult>();
      }

      var results = new List<WebSearchResult>(maxResults);
      foreach (Match match in DuckResultRegex.Matches(html))
      {
        if (results.Count >= maxResults)
        {
          break;
        }

        var href = WebUtility.HtmlDecode(match.Groups["href"].Value);
        var resolved = ResolveDuckDuckGoHref(href);
        if (string.IsNullOrWhiteSpace(resolved))
        {
          continue;
        }

        var title = StripTags(WebUtility.HtmlDecode(match.Groups["title"].Value)).Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
          title = resolved;
        }

        results.Add(new WebSearchResult(title, resolved, title));
      }

      return results
        .GroupBy(x => NormalizeUrl(x.Url))
        .Select(group => group.First())
        .Take(maxResults)
        .ToList();
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "DuckDuckGo HTML fallback search failed for query");
      return Array.Empty<WebSearchResult>();
    }
  }

  private static string ResolveDuckDuckGoHref(string href)
  {
    if (string.IsNullOrWhiteSpace(href))
    {
      return string.Empty;
    }

    if (Uri.TryCreate(href, UriKind.Absolute, out var absolute))
    {
      if ((absolute.Host.Equals("duckduckgo.com", StringComparison.OrdinalIgnoreCase) ||
           absolute.Host.Equals("html.duckduckgo.com", StringComparison.OrdinalIgnoreCase)) &&
          absolute.AbsolutePath.Equals("/l/", StringComparison.OrdinalIgnoreCase))
      {
        var query = absolute.Query.TrimStart('?')
          .Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var pair in query)
        {
          if (!pair.StartsWith("uddg=", StringComparison.OrdinalIgnoreCase))
          {
            continue;
          }

          return Uri.UnescapeDataString(pair["uddg=".Length..]);
        }
      }

      return absolute.ToString();
    }

    return string.Empty;
  }

  private static string StripTags(string input)
    => Regex.Replace(input, "<.*?>", string.Empty).Trim();

  private static string NormalizeUrl(string? url)
    => string.IsNullOrWhiteSpace(url) ? string.Empty : url.Trim().ToLowerInvariant();

  private static void FlattenRelatedTopics(
    DuckDuckGoRelatedTopic[]? topics,
    List<WebSearchResult> results,
    int maxResults)
  {
    if (topics is null || topics.Length == 0 || results.Count >= maxResults)
    {
      return;
    }

    foreach (var topic in topics)
    {
      if (results.Count >= maxResults)
      {
        break;
      }

      if (!string.IsNullOrWhiteSpace(topic.Text) && !string.IsNullOrWhiteSpace(topic.FirstURL))
      {
        results.Add(new WebSearchResult(
          topic.Text,
          topic.FirstURL,
          topic.Text));
      }

      if (topic.Topics is { Length: > 0 })
      {
        FlattenRelatedTopics(topic.Topics, results, maxResults);
      }
    }
  }

  private sealed class DuckDuckGoResponse
  {
    public string? Heading { get; set; }
    public string? AbstractText { get; set; }
    public string? AbstractUrl { get; set; }
    public DuckDuckGoRelatedTopic[]? RelatedTopics { get; set; }
  }

  private sealed class DuckDuckGoRelatedTopic
  {
    public string? Text { get; set; }
    public string? FirstURL { get; set; }
    public DuckDuckGoRelatedTopic[]? Topics { get; set; }
  }

  private sealed class WikipediaSearchResponse
  {
    public WikipediaSearchQuery? Query { get; set; }
  }

  private sealed class WikipediaSearchQuery
  {
    public WikipediaSearchItem[]? Search { get; set; }
  }

  private sealed class WikipediaSearchItem
  {
    public string? Title { get; set; }
    public string? Snippet { get; set; }
  }
}

public sealed record WebSearchResult(
  string Title,
  string Url,
  string Snippet
);
