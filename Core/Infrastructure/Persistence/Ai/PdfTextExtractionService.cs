using System.Net;
using System.Text;
using UglyToad.PdfPig;
using Core.Infrastructure.Security;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class PdfTextExtractionService(
  IWebHostEnvironment env,
  IHttpClientFactory httpClientFactory,
  OutboundRequestPolicy outboundPolicy,
  OutboundRequestOptions outboundOptions,
  ILogger<PdfTextExtractionService> logger)
{
  private readonly IWebHostEnvironment _env = env;
  private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
  private readonly OutboundRequestPolicy _outboundPolicy = outboundPolicy;
  private readonly OutboundRequestOptions _outboundOptions = outboundOptions;
  private readonly ILogger<PdfTextExtractionService> _logger = logger;

  public async Task<PdfExtractionResult> ExtractAsync(string docsUrl, long maxFileSizeBytes, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(docsUrl))
    {
      return new PdfExtractionResult(string.Empty, 0);
    }

    await using var stream = await OpenFileStreamAsync(docsUrl, maxFileSizeBytes, ct);
    if (stream is null)
    {
      return new PdfExtractionResult(string.Empty, 0);
    }

    var extracted = ExtractTextFromPdf(stream);
    return new PdfExtractionResult(extracted.Text.Trim(), extracted.PageCount);
  }

  public async Task<int> GetPageCountAsync(string docsUrl, long maxFileSizeBytes, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(docsUrl))
    {
      return 0;
    }

    await using var stream = await OpenFileStreamAsync(docsUrl, maxFileSizeBytes, ct);
    if (stream is null)
    {
      return 0;
    }

    stream.Position = 0;
    using var document = PdfDocument.Open(stream);
    return document.NumberOfPages;
  }

  private async Task<MemoryStream?> OpenFileStreamAsync(string docsUrl, long maxFileSizeBytes, CancellationToken ct)
  {
    if (TryResolveLocalUploadPath(docsUrl, out var localPath) && File.Exists(localPath))
    {
      var fileInfo = new FileInfo(localPath);
      if (fileInfo.Length > maxFileSizeBytes)
      {
        throw new InvalidOperationException($"PDF file is too large. Max allowed is {maxFileSizeBytes} bytes.");
      }

      var bytes = await File.ReadAllBytesAsync(localPath, ct);
      return new MemoryStream(bytes);
    }

    if (!_outboundPolicy.TryValidate(docsUrl, out var safe, out var err))
    {
      throw new InvalidOperationException(err);
    }

    var client = _httpClientFactory.CreateClient("outbound");
    using var req = new HttpRequestMessage(HttpMethod.Get, safe);
    using var response = await SendWithRedirectsAsync(client, req, ct);
    response.EnsureSuccessStatusCode();

    var contentLength = response.Content.Headers.ContentLength;
    if (contentLength.HasValue && contentLength.Value > maxFileSizeBytes)
    {
      throw new InvalidOperationException($"PDF file is too large. Max allowed is {maxFileSizeBytes} bytes.");
    }

    await using var responseStream = await response.Content.ReadAsStreamAsync(ct);
    var buffer = new byte[81920];
    var totalRead = 0L;
    var output = new MemoryStream();

    while (true)
    {
      var read = await responseStream.ReadAsync(buffer, ct);
      if (read == 0)
      {
        break;
      }

      totalRead += read;
      if (totalRead > maxFileSizeBytes)
      {
        output.Dispose();
        throw new InvalidOperationException($"PDF file is too large. Max allowed is {maxFileSizeBytes} bytes.");
      }

      await output.WriteAsync(buffer.AsMemory(0, read), ct);
    }

    output.Position = 0;
    return output;
  }

  private static (string Text, int PageCount) ExtractTextFromPdf(Stream stream)
  {
    stream.Position = 0;

    using var document = PdfDocument.Open(stream);
    var builder = new StringBuilder(capacity: 32_000);

    foreach (var page in document.GetPages())
    {
      builder.AppendLine(page.Text);
    }

    return (builder.ToString(), document.NumberOfPages);
  }

  private bool TryResolveLocalUploadPath(string docsUrl, out string path)
  {
    path = string.Empty;

    if (!Uri.TryCreate(docsUrl, UriKind.Absolute, out var uri))
    {
      return false;
    }

    var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
    var uploadsIndex = Array.FindIndex(segments, x => x.Equals("uploads", StringComparison.OrdinalIgnoreCase));
    if (uploadsIndex < 0 || uploadsIndex == segments.Length - 1)
    {
      return false;
    }

    var uploadsRoot = Path.Combine(_env.WebRootPath ?? "wwwroot", "uploads");
    var tail = segments[(uploadsIndex + 1)..];
    if (tail.Any(s => s == "." || s == ".." || s.Contains("..", StringComparison.Ordinal)))
    {
      return false;
    }

    // Build path and ensure it stays within uploadsRoot.
    var combined = Path.Combine(uploadsRoot, Path.Combine(tail));
    var fullRoot = Path.GetFullPath(uploadsRoot) + Path.DirectorySeparatorChar;
    var full = Path.GetFullPath(combined);
    if (!full.StartsWith(fullRoot, StringComparison.Ordinal))
    {
      return false;
    }

    path = full;
    return true;
  }

  private async Task<HttpResponseMessage> SendWithRedirectsAsync(HttpClient client, HttpRequestMessage initial, CancellationToken ct)
  {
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

public sealed record PdfExtractionResult(string Text, int PageCount);
