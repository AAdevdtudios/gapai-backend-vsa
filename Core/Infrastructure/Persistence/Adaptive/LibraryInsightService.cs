using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Core.Domain.Entities;
using Core.Domain.Entities.Adaptive;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Adaptive;

public sealed class LibraryInsightService(
  IServiceScopeFactory scopeFactory,
  ILogger<LibraryInsightService> logger)
{
  private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
  private readonly ILogger<LibraryInsightService> _logger = logger;
  private readonly Channel<(Guid LibraryItemId, Guid OwnerUserId)> _queue = Channel.CreateUnbounded<(Guid, Guid)>();
  private readonly ConcurrentDictionary<Guid, byte> _pending = new();

  public async Task EnqueueAsync(Guid libraryItemId, Guid ownerUserId, CancellationToken ct = default)
  {
    if (!_pending.TryAdd(libraryItemId, 0))
    {
      return;
    }

    await _queue.Writer.WriteAsync((libraryItemId, ownerUserId), ct);
  }

  internal IAsyncEnumerable<(Guid LibraryItemId, Guid OwnerUserId)> ReadAllAsync(CancellationToken ct)
    => _queue.Reader.ReadAllAsync(ct);

  internal async Task ProcessOneAsync(Guid libraryItemId, Guid ownerUserId, CancellationToken ct)
  {
    try
    {
      using var scope = _scopeFactory.CreateScope();
      var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
      var ai = scope.ServiceProvider.GetRequiredService<LibraryInsightAiClient>();

      var item = await db.LibraryItems
        .SingleOrDefaultAsync(x => x.Id == libraryItemId && x.OwnerUserId == ownerUserId && !x.IsDeleted, ct);

      if (item is null || string.IsNullOrWhiteSpace(item.Content) || item.IngestionStatus != LibraryIngestionStatus.Ready)
      {
        return;
      }

      var segments = BuildSegments(item.Content, 1400, 200)
        .Take(24)
        .ToList();

      await db.Set<LibraryInsightSegment>()
        .Where(x => x.LibraryItemId == libraryItemId)
        .ExecuteDeleteAsync(ct);

      var entities = new List<LibraryInsightSegment>(segments.Count);
      var summaries = new List<string>();

      for (var i = 0; i < segments.Count; i++)
      {
        var segment = segments[i];
        var analysis = await ai.AnalyzeSegmentAsync(segment.Text, i, ct);

        summaries.Add($"[{analysis.Heading}] {analysis.Summary}");

        entities.Add(new LibraryInsightSegment
        {
          LibraryItemId = item.Id,
          OwnerUserId = item.OwnerUserId,
          SegmentIndex = i,
          Heading = analysis.Heading,
          Summary = analysis.Summary,
          KeywordsJson = JsonSerializer.Serialize(analysis.Keywords),
          DifficultyScore = analysis.Difficulty,
          QuestionabilityScore = analysis.Questionability,
          CharStart = segment.Start,
          CharEnd = segment.End,
          CreatedAtUtc = DateTimeOffset.UtcNow
        });
      }

      if (entities.Count > 0)
      {
        await db.Set<LibraryInsightSegment>().AddRangeAsync(entities, ct);
      }

      item.AiSummary = string.Join("\n", summaries.Take(10));
      item.AiInsightVersion = "insight-v1";
      item.AiLastAnalyzedAtUtc = DateTimeOffset.UtcNow;
      item.UpdatedAtUtc = DateTimeOffset.UtcNow;

      await db.SaveChangesAsync(ct);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to process library insight for item {libraryItemId}", libraryItemId);
    }
    finally
    {
      _pending.TryRemove(libraryItemId, out _);
    }
  }

  private static List<(string Text, int Start, int End)> BuildSegments(string content, int chunkSize, int overlap)
  {
    var list = new List<(string Text, int Start, int End)>();
    var start = 0;

    while (start < content.Length)
    {
      var length = Math.Min(chunkSize, content.Length - start);
      var end = start + length;
      var chunk = content[start..end].Trim();
      if (!string.IsNullOrWhiteSpace(chunk))
      {
        list.Add((chunk, start, end));
      }

      start += Math.Max(1, chunkSize - overlap);
    }

    return list;
  }
}

public sealed class LibraryInsightWorker(LibraryInsightService insightService, ILogger<LibraryInsightWorker> logger) : BackgroundService
{
  private readonly LibraryInsightService _insightService = insightService;
  private readonly ILogger<LibraryInsightWorker> _logger = logger;

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    await foreach (var job in _insightService.ReadAllAsync(stoppingToken))
    {
      var attempt = 0;
      var delay = TimeSpan.FromSeconds(1);
      while (attempt < 3 && !stoppingToken.IsCancellationRequested)
      {
        try
        {
          attempt++;
          await _insightService.ProcessOneAsync(job.LibraryItemId, job.OwnerUserId, stoppingToken);
          break;
        }
        catch (OperationCanceledException)
        {
          return;
        }
        catch (Exception ex)
        {
          _logger.LogError(ex, "Library insight worker error for {libraryItemId} attempt {attempt}", job.LibraryItemId, attempt);
          if (attempt >= 3)
          {
            break;
          }

          await Task.Delay(delay, stoppingToken);
          delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
        }
      }
    }
  }
}
