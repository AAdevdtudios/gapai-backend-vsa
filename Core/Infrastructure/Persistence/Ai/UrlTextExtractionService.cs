using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Security;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class UrlTextExtractionService(
  IHttpClientFactory httpClientFactory,
  OutboundRequestPolicy outboundPolicy,
  OutboundRequestOptions outboundOptions,
  AiOptions options,
  ILogger<UrlTextExtractionService> logger)
{
  private static readonly Regex ScriptStyleRegex = new("<(script|style|noscript|svg)[^>]*>.*?</\\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
  private static readonly Regex HtmlCommentRegex = new("<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
  private static readonly Regex BoilerplateBlockRegex = new("<(nav|header|footer|aside)[^>]*>.*?</\\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
  private static readonly Regex TagRegex = new("<[^>]+>", RegexOptions.Singleline | RegexOptions.Compiled);
  private static readonly Regex MultiBlankLinesRegex = new("\\n{3,}", RegexOptions.Compiled);
  private static readonly Regex WhitespaceRegex = new("[\\t\\f\\v ]+", RegexOptions.Compiled);

  private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
  private readonly OutboundRequestPolicy _outboundPolicy = outboundPolicy;
  private readonly OutboundRequestOptions _outboundOptions = outboundOptions;
  private readonly AiOptions _options = options;
  private readonly ILogger<UrlTextExtractionService> _logger = logger;

  public sealed record UrlProbeResult(bool Success, string MediaType, string? FileName, string? Error);

  public async Task<UrlProbeResult> ProbeAsync(string url, CancellationToken ct = default)
  {
    try
    {
      if (!_outboundPolicy.TryValidate(url, out var safe, out var err))
      {
        return new UrlProbeResult(false, string.Empty, null, err);
      }

      var client = _httpClientFactory.CreateClient("outbound");
      client.Timeout = TimeSpan.FromSeconds(10);
      client.DefaultRequestHeaders.UserAgent.ParseAdd("GapAiBot/1.0");

      // Try HEAD first (cheap). If not allowed, fall back to GET headers-only.
      using var head = new HttpRequestMessage(HttpMethod.Head, safe);
      using var headResp = await SendWithRedirectsAsync(client, head, ct);

      if (headResp.IsSuccessStatusCode)
      {
        var mediaType = headResp.Content.Headers.ContentType?.MediaType ?? string.Empty;
        var fileName = headResp.Content.Headers.ContentDisposition?.FileNameStar ?? headResp.Content.Headers.ContentDisposition?.FileName;
        return new UrlProbeResult(true, mediaType, fileName, null);
      }

      if (headResp.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound)
      {
        using var getReq = new HttpRequestMessage(HttpMethod.Get, safe);
        using var getResp = await SendWithRedirectsAsync(client, getReq, ct);
        if (!getResp.IsSuccessStatusCode)
        {
          return new UrlProbeResult(false, string.Empty, null, $"URL fetch failed: {(int)getResp.StatusCode}");
        }

        var mediaType = getResp.Content.Headers.ContentType?.MediaType ?? string.Empty;
        var fileName = getResp.Content.Headers.ContentDisposition?.FileNameStar ?? getResp.Content.Headers.ContentDisposition?.FileName;
        return new UrlProbeResult(true, mediaType, fileName, null);
      }

      return new UrlProbeResult(false, string.Empty, null, $"URL probe failed: {(int)headResp.StatusCode}");
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to probe URL");
      return new UrlProbeResult(false, string.Empty, null, "URL probe failed.");
    }
  }

  public async Task<(string Text, string? Error)> ExtractAsync(string url, CancellationToken ct = default)
  {
    try
    {
      if (!_outboundPolicy.TryValidate(url, out var safe, out var err))
      {
        return (string.Empty, err);
      }

      var client = _httpClientFactory.CreateClient("outbound");
      client.Timeout = TimeSpan.FromSeconds(10);
      client.DefaultRequestHeaders.UserAgent.ParseAdd("GapAiBot/1.0");
      client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");

      using var req = new HttpRequestMessage(HttpMethod.Get, safe);
      using var response = await SendWithRedirectsAsync(client, req, ct);
      if (!response.IsSuccessStatusCode)
      {
        return (string.Empty, $"URL fetch failed: {(int)response.StatusCode}");
      }

      var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
      if (!contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) &&
          !contentType.Contains("html", StringComparison.OrdinalIgnoreCase) &&
          !contentType.Contains("xml", StringComparison.OrdinalIgnoreCase))
      {
        return (string.Empty, $"Unsupported content-type: {contentType}");
      }

      await using var stream = await response.Content.ReadAsStreamAsync(ct);
      var buffer = await ReadUpToAsync(stream, _options.MaxUrlBytes, ct);
      if (buffer.Length >= _options.MaxUrlBytes)
      {
        return (string.Empty, "URL content too large.");
      }

      var html = DecodeHtml(buffer, response.Content.Headers.ContentType?.CharSet);
      var text = ExtractReadableText(html);
      if (text.Length > _options.MaxUrlContentChars)
      {
        text = text[.._options.MaxUrlContentChars];
      }

      if (text.Length < _options.MinUrlContentChars)
      {
        return (string.Empty, "Not enough text content extracted.");
      }

      return (text, null);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to extract text from URL");
      return (string.Empty, "URL extraction failed.");
    }
  }

  private static string DecodeHtml(byte[] buffer, string? charset)
  {
    if (buffer.Length == 0)
    {
      return string.Empty;
    }

    try
    {
      if (!string.IsNullOrWhiteSpace(charset))
      {
        var enc = Encoding.GetEncoding(charset.Trim('"', '\'', ' ').Trim());
        return enc.GetString(buffer);
      }
    }
    catch
    {
      // ignore and fall back
    }

    return Encoding.UTF8.GetString(buffer);
  }

  private static async Task<byte[]> ReadUpToAsync(Stream stream, int maxBytes, CancellationToken ct)
  {
    var buffer = new byte[8192];
    using var ms = new MemoryStream();
    int read;
    while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
    {
      if (ms.Length + read > maxBytes)
      {
        var remaining = maxBytes - (int)ms.Length;
        if (remaining > 0)
        {
          ms.Write(buffer, 0, remaining);
        }
        break;
      }

      ms.Write(buffer, 0, read);
    }

    return ms.ToArray();
  }

  private static string ExtractReadableText(string html)
  {
    if (string.IsNullOrWhiteSpace(html))
    {
      return string.Empty;
    }

    // 1) Prefer main content blocks when possible.
    var candidate = TryExtractBlock(html, "article")
      ?? TryExtractBlock(html, "main")
      ?? TryExtractBlock(html, "body")
      ?? html;

    // 2) Remove scripts/styles and common boilerplate blocks.
    candidate = HtmlCommentRegex.Replace(candidate, " ");
    candidate = ScriptStyleRegex.Replace(candidate, " ");
    candidate = BoilerplateBlockRegex.Replace(candidate, " ");

    // 3) Convert common block tags to newlines to preserve structure before stripping tags.
    candidate = ReplaceBlockTagsWithNewlines(candidate);

    // 4) Strip tags and decode entities.
    candidate = TagRegex.Replace(candidate, " ");
    candidate = WebUtility.HtmlDecode(candidate);

    // 5) Normalize whitespace while preserving newlines.
    candidate = candidate.Replace("\r\n", "\n").Replace('\r', '\n');
    var lines = candidate
      .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(l => WhitespaceRegex.Replace(l, " ").Trim())
      .Where(l => l.Length > 0)
      .ToList();

    // Drop ultra-short lines to reduce nav noise (but keep headings).
    lines = lines.Where(l => l.Length >= 20 || l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 6).ToList();

    var joined = string.Join("\n", lines);
    joined = MultiBlankLinesRegex.Replace(joined, "\n\n").Trim();
    return joined;
  }

  private static string? TryExtractBlock(string html, string tag)
  {
    // Cheap extraction: take the first <tag ...> ... </tag> block.
    var open = $"<{tag}";
    var close = $"</{tag}>";
    var start = html.IndexOf(open, StringComparison.OrdinalIgnoreCase);
    if (start < 0) return null;

    var end = html.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
    if (end <= start) return null;

    end += close.Length;
    var slice = html[start..end];
    return slice.Length < 64 ? null : slice;
  }

  private static string ReplaceBlockTagsWithNewlines(string html)
  {
    // Insert newlines around tags that typically represent structure.
    var s = html;
    var tags = new[]
    {
      "p","div","br","hr","li",
      "h1","h2","h3","h4","h5","h6",
      "section","article","main",
      "table","tr","td","th",
      "blockquote"
    };

    foreach (var t in tags)
    {
      s = Regex.Replace(s, $"</{t}>", "\n", RegexOptions.IgnoreCase);
      if (t is "br" or "hr")
      {
        s = Regex.Replace(s, $"<{t}[^>]*>", "\n", RegexOptions.IgnoreCase);
      }
      else
      {
        s = Regex.Replace(s, $"<{t}[^>]*>", "\n", RegexOptions.IgnoreCase);
      }
    }

    return s;
  }

  private async Task<HttpResponseMessage> SendWithRedirectsAsync(HttpClient client, HttpRequestMessage initial, CancellationToken ct)
  {
    // We need to validate redirect targets to avoid SSRF via open redirects.
    var req = initial;
    var redirectCount = 0;
    while (true)
    {
      var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
      if (resp.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
      {
        if (redirectCount++ >= Math.Max(0, _outboundOptions.MaxRedirects))
        {
          resp.Dispose();
          return new HttpResponseMessage(HttpStatusCode.BadRequest)
          {
            Content = new StringContent("Too many redirects.")
          };
        }

        var location = resp.Headers.Location?.ToString();
        if (string.IsNullOrWhiteSpace(location))
        {
          return resp;
        }

        if (!_outboundPolicy.TryValidateRedirect(req.RequestUri!, location, out var next, out _))
        {
          resp.Dispose();
          return new HttpResponseMessage(HttpStatusCode.BadRequest)
          {
            Content = new StringContent("Redirect target blocked.")
          };
        }

        resp.Dispose();
        req = new HttpRequestMessage(req.Method, next);
        continue;
      }

      return resp;
    }
  }
}
