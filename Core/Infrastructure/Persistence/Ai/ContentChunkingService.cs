using Core.Domain.Entities;
using Core.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class ContentChunkingService
{
  private readonly AppDbContext _db;
  private readonly IAiClient _aiClient;
  private readonly AiOptions _options;
  private readonly ILogger<ContentChunkingService> _logger;

  public ContentChunkingService(
    AppDbContext db,
    IAiClient aiClient,
    AiOptions options,
    ILogger<ContentChunkingService> logger)
  {
    _db = db;
    _aiClient = aiClient;
    _options = options;
    _logger = logger;
  }

  public async Task ChunkAndEmbedContentAsync(LibraryItem libraryItem, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(libraryItem.Content))
    {
      await _db.LibraryChunks
        .Where(x => x.LibraryItemId == libraryItem.Id)
        .ExecuteDeleteAsync(ct);
      return;
    }

    await _db.LibraryChunks
      .Where(x => x.LibraryItemId == libraryItem.Id)
      .ExecuteDeleteAsync(ct);

    var chunks = ChunkText(libraryItem.Content, _options.ChunkSize, _options.ChunkOverlap);
    if (chunks.Count == 0)
    {
      return;
    }

    var entities = new List<LibraryChunk>(chunks.Count);

    foreach (var chunkText in chunks)
    {
      try
      {
        var embedding = await _aiClient.EmbedAsync(chunkText, ct);
        if (embedding.Length == 0)
        {
          continue;
        }

        entities.Add(new LibraryChunk
        {
          LibraryItemId = libraryItem.Id,
          OwnerUserId = libraryItem.OwnerUserId,
          Text = chunkText,
          CharCount = chunkText.Length,
          TokenCount = EstimateTokenCount(chunkText),
          Embedding = embedding,
          CreatedAtUtc = DateTimeOffset.UtcNow
        });
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed embedding one chunk for item {itemId}", libraryItem.Id);
      }
    }

    if (entities.Count == 0)
    {
      return;
    }

    await _db.LibraryChunks.AddRangeAsync(entities, ct);
    await _db.SaveChangesAsync(ct);
  }

  private static List<string> ChunkText(string text, int chunkSize, int overlap)
  {
    if (chunkSize <= 0)
    {
      chunkSize = 1000;
    }

    if (overlap < 0 || overlap >= chunkSize)
    {
      overlap = 150;
    }

    var chunks = new List<string>();
    var start = 0;

    while (start < text.Length)
    {
      var length = Math.Min(chunkSize, text.Length - start);
      var chunk = text.Substring(start, length).Trim();

      if (!string.IsNullOrWhiteSpace(chunk))
      {
        chunks.Add(chunk);
      }

      start += chunkSize - overlap;
    }

    return chunks;
  }

  private static int EstimateTokenCount(string text)
    => (int)Math.Ceiling(text.Length / 4.0);
}
