using Core.Domain.Entities;
using System.IO;
using Core.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class LibraryContentIngestionService(
  AppDbContext db,
  PdfTextExtractionService pdfTextExtractionService,
  UrlTextExtractionService urlTextExtractionService,
  ContentChunkingService chunkingService,
  AiOptions aiOptions,
  ILogger<LibraryContentIngestionService> logger)
{
  private readonly AppDbContext _db = db;
  private readonly PdfTextExtractionService _pdfTextExtractionService = pdfTextExtractionService;
  private readonly UrlTextExtractionService _urlTextExtractionService = urlTextExtractionService;
  private readonly ContentChunkingService _chunkingService = chunkingService;
  private readonly AiOptions _aiOptions = aiOptions;
  private readonly ILogger<LibraryContentIngestionService> _logger = logger;

  public async Task IngestAsync(Guid libraryItemId, Guid ownerUserId, CancellationToken ct = default)
  {
    var libraryItem = await _db.LibraryItems
      .SingleOrDefaultAsync(x => x.Id == libraryItemId && x.OwnerUserId == ownerUserId && !x.IsDeleted, ct);

    if (libraryItem is null)
    {
      return;
    }

    var originalContent = libraryItem.Content;
    var originalStatus = libraryItem.IngestionStatus;
    var originalError = libraryItem.IngestionError;

    if (libraryItem.LibraryItemType == LibraryItemType.Docs && !string.IsNullOrWhiteSpace(libraryItem.DocsUrl))
    {
      var extension = GetExtension(libraryItem.DocsUrl);
      if (!string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase))
      {
        libraryItem.IngestionStatus = LibraryIngestionStatus.Unsupported;
        libraryItem.IngestionError = "Unsupported document type. Only PDF is supported.";
        libraryItem.ContentProcessedAtUtc = null;
        libraryItem.ProcessedPageCount = 0;
      }
      else
      try
      {
        libraryItem.IngestionStatus = LibraryIngestionStatus.Processing;
        libraryItem.IngestionError = string.Empty;
        var extracted = await _pdfTextExtractionService.ExtractAsync(
          libraryItem.DocsUrl,
          _aiOptions.MaxFileSizeBytes,
          ct);
        libraryItem.Content = extracted.Text;
        libraryItem.ProcessedPageCount = extracted.PageCount;
        if (!string.IsNullOrWhiteSpace(libraryItem.Content))
        {
          libraryItem.ContentProcessedAtUtc = DateTimeOffset.UtcNow;
          libraryItem.IngestionStatus = LibraryIngestionStatus.Ready;
        }
        else
        {
          libraryItem.IngestionStatus = LibraryIngestionStatus.Failed;
          libraryItem.IngestionError = "No text extracted from document.";
        }
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed PDF extraction for library item {itemId}", libraryItem.Id);
        libraryItem.IngestionStatus = LibraryIngestionStatus.Failed;
        libraryItem.IngestionError = "PDF extraction failed.";
      }
    }

    if (libraryItem.LibraryItemType == LibraryItemType.Url)
    {
      if (!string.IsNullOrWhiteSpace(libraryItem.Content))
      {
        libraryItem.IngestionStatus = LibraryIngestionStatus.Ready;
        libraryItem.ContentProcessedAtUtc ??= DateTimeOffset.UtcNow;
      }
      else
      {
        var probe = await _urlTextExtractionService.ProbeAsync(libraryItem.Url, ct);
        var mediaType = probe.Success ? probe.MediaType : string.Empty;
        var inferredPdf = mediaType.Contains("pdf", StringComparison.OrdinalIgnoreCase);
        var inferredEpub = (!string.IsNullOrWhiteSpace(mediaType) && mediaType.Contains("epub", StringComparison.OrdinalIgnoreCase))
          || (!string.IsNullOrWhiteSpace(probe.FileName) && probe.FileName.Contains(".epub", StringComparison.OrdinalIgnoreCase));

        // Fallback: extension check if probe is unavailable.
        var extension = GetExtension(libraryItem.Url);
        if (string.Equals(extension, ".epub", StringComparison.OrdinalIgnoreCase) || inferredEpub)
        {
          libraryItem.IngestionStatus = LibraryIngestionStatus.Unsupported;
          libraryItem.IngestionError = "Unsupported URL content type: EPUB.";
        }
        else if (inferredPdf || string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
          try
          {
            libraryItem.IngestionStatus = LibraryIngestionStatus.Processing;
            libraryItem.IngestionError = string.Empty;
            var extracted = await _pdfTextExtractionService.ExtractAsync(
              libraryItem.Url,
              _aiOptions.MaxFileSizeBytes,
              ct);
            libraryItem.Content = extracted.Text;
            libraryItem.ProcessedPageCount = extracted.PageCount;
            if (!string.IsNullOrWhiteSpace(libraryItem.Content))
            {
              libraryItem.ContentProcessedAtUtc = DateTimeOffset.UtcNow;
              libraryItem.IngestionStatus = LibraryIngestionStatus.Ready;
            }
            else
            {
              libraryItem.IngestionStatus = LibraryIngestionStatus.Failed;
              libraryItem.IngestionError = "No text extracted from URL PDF.";
            }
          }
          catch (Exception ex)
          {
            _logger.LogWarning(ex, "Failed URL PDF extraction for library item {itemId}", libraryItem.Id);
            libraryItem.IngestionStatus = LibraryIngestionStatus.Failed;
            libraryItem.IngestionError = "URL PDF extraction failed.";
          }
        }
        else
        {
          libraryItem.IngestionStatus = LibraryIngestionStatus.Processing;
          libraryItem.IngestionError = string.Empty;
          var (text, error) = await _urlTextExtractionService.ExtractAsync(libraryItem.Url, ct);
          if (!string.IsNullOrWhiteSpace(text))
          {
            libraryItem.Content = text;
            libraryItem.ContentProcessedAtUtc = DateTimeOffset.UtcNow;
            libraryItem.IngestionStatus = LibraryIngestionStatus.Ready;
          }
          else
          {
            libraryItem.IngestionStatus = LibraryIngestionStatus.Failed;
            libraryItem.IngestionError = error ?? (probe.Success && !string.IsNullOrWhiteSpace(mediaType)
              ? $"URL content extraction failed (content-type: {mediaType})."
              : "URL content extraction failed.");
          }
        }
      }
    }

    if (libraryItem.LibraryItemType == LibraryItemType.Note)
    {
      if (!string.IsNullOrWhiteSpace(libraryItem.Content))
      {
        libraryItem.IngestionStatus = LibraryIngestionStatus.Ready;
        libraryItem.IngestionError = string.Empty;
        libraryItem.ContentProcessedAtUtc ??= DateTimeOffset.UtcNow;
      }
      else
      {
        libraryItem.IngestionStatus = LibraryIngestionStatus.Pending;
        libraryItem.IngestionError = "Note has no content.";
      }
    }

    if (libraryItem.Content != originalContent
        || libraryItem.IngestionStatus != originalStatus
        || libraryItem.IngestionError != originalError)
    {
      libraryItem.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _db.SaveChangesAsync(ct);
    }

    await _chunkingService.ChunkAndEmbedContentAsync(libraryItem, ct);
  }

  private static string GetExtension(string url)
  {
    if (string.IsNullOrWhiteSpace(url))
    {
      return string.Empty;
    }

    try
    {
      var uri = new Uri(url, UriKind.Absolute);
      return Path.GetExtension(uri.AbsolutePath);
    }
    catch
    {
      return Path.GetExtension(url);
    }
  }
}
