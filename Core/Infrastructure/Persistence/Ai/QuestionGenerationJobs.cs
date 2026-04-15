using System.Collections.Concurrent;
using System.Threading.Channels;
using Core.Infrastructure.Analytics;
using Core.Shared.Contracts;

namespace Core.Infrastructure.Persistence.Ai;

public static class QuestionJobStatuses
{
  public const string Pending = "pending";
  public const string Running = "running";
  public const string Completed = "completed";
  public const string Failed = "failed";
}

public sealed record QuestionGenerationJobAccepted(Guid JobId, string Status);

public sealed record QuestionGenerationJobStatus(
  Guid JobId,
  string Status,
  int Progress,
  string? Message,
  DateTimeOffset CreatedAtUtc,
  DateTimeOffset? CompletedAtUtc);

public sealed record QuestionGenerationJobResult(
  Guid JobId,
  string Status,
  IReadOnlyList<GeneratedQuestion>? Questions,
  string? Message);

internal sealed class QuestionGenerationJobState
{
  public required Guid JobId { get; init; }
  public required Guid OwnerUserId { get; init; }
  public required GenerateQuestionsRequest Request { get; init; }
  public string Status { get; set; } = QuestionJobStatuses.Pending;
  public int Progress { get; set; }
  public string? Message { get; set; }
  public IReadOnlyList<GeneratedQuestion>? Questions { get; set; }
  public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
  public DateTimeOffset? CompletedAtUtc { get; set; }
}

public sealed class QuestionGenerationJobService
{
  private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>();
  private readonly ConcurrentDictionary<Guid, QuestionGenerationJobState> _jobs = new();
  private readonly IServiceScopeFactory _scopeFactory;
  private readonly ILogger<QuestionGenerationJobService> _logger;

  public QuestionGenerationJobService(
    IServiceScopeFactory scopeFactory,
    ILogger<QuestionGenerationJobService> logger)
  {
    _scopeFactory = scopeFactory;
    _logger = logger;
  }

  public async Task<QuestionGenerationJobAccepted> EnqueueAsync(
    CurrentUser actor,
    GenerateQuestionsRequest request,
    CancellationToken ct)
  {
    var jobId = Guid.NewGuid();
    var state = new QuestionGenerationJobState
    {
      JobId = jobId,
      OwnerUserId = actor.UserId,
      Request = request,
      Status = QuestionJobStatuses.Pending,
      Progress = 0,
      Message = "Queued"
    };

    _jobs[jobId] = state;
    await _queue.Writer.WriteAsync(jobId, ct);

    return new QuestionGenerationJobAccepted(jobId, state.Status);
  }

  public bool TryGetStatus(CurrentUser actor, Guid jobId, out QuestionGenerationJobStatus? status)
  {
    status = null;
    if (!_jobs.TryGetValue(jobId, out var state) || state.OwnerUserId != actor.UserId)
    {
      return false;
    }

    status = new QuestionGenerationJobStatus(
      state.JobId,
      state.Status,
      state.Progress,
      state.Message,
      state.CreatedAtUtc,
      state.CompletedAtUtc);

    return true;
  }

  public bool TryGetResult(CurrentUser actor, Guid jobId, out QuestionGenerationJobResult? result)
  {
    result = null;
    if (!_jobs.TryGetValue(jobId, out var state) || state.OwnerUserId != actor.UserId)
    {
      return false;
    }

    result = new QuestionGenerationJobResult(
      state.JobId,
      state.Status,
      state.Questions,
      state.Message);

    return true;
  }

  internal IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct)
    => _queue.Reader.ReadAllAsync(ct);

  internal async Task ProcessJobAsync(Guid jobId, CancellationToken ct)
  {
    if (!_jobs.TryGetValue(jobId, out var state))
    {
      return;
    }

    state.Status = QuestionJobStatuses.Running;
    state.Progress = 10;
    state.Message = "Generating questions";

    var maxAttempts = 3;
    var delay = TimeSpan.FromSeconds(1);

    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
      try
      {
        using var scope = _scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<QuestionGenerationService>();
        var activityLogService = scope.ServiceProvider.GetRequiredService<ActivityLogService>();

        var actor = new CurrentUser(
          state.OwnerUserId,
          string.Empty,
          "user");

        var generated = await service.GenerateQuestionsAsync(actor, state.Request, ct);

        if (!generated.Success || generated.Questions is null)
        {
          state.Message = generated.Message;
          if (attempt < maxAttempts)
          {
            _logger.LogWarning("Question job {jobId} attempt {attempt} failed: {message}", jobId, attempt, generated.Message);
            await Task.Delay(delay, ct);
            delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
            continue;
          }

          state.Status = QuestionJobStatuses.Failed;
          state.Progress = 100;
          state.CompletedAtUtc = DateTimeOffset.UtcNow;
          return;
        }

        state.Questions = generated.Questions;
        state.Status = QuestionJobStatuses.Completed;
        state.Progress = 100;
        state.Message = "Completed";
        state.CompletedAtUtc = DateTimeOffset.UtcNow;
        await activityLogService.LogAsync(
          actor.UserId,
          "question-generated",
          "Generated adaptive questions",
          $"{generated.Questions.Count} question(s) generated",
          libraryItemId: state.Request.LibraryItemId,
          quantity: generated.Questions.Count,
          isStudyActivity: true,
          ct: ct);
        return;
      }
      catch (OperationCanceledException)
      {
        throw;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Question job {jobId} failed on attempt {attempt}", jobId, attempt);
        state.Message = "Generation failed";
        if (attempt < maxAttempts)
        {
          await Task.Delay(delay, ct);
          delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
          continue;
        }

        state.Status = QuestionJobStatuses.Failed;
        state.Progress = 100;
        state.CompletedAtUtc = DateTimeOffset.UtcNow;
        return;
      }
    }
  }
}

public sealed class QuestionGenerationJobWorker(
  QuestionGenerationJobService jobs,
  ILogger<QuestionGenerationJobWorker> logger) : BackgroundService
{
  private readonly QuestionGenerationJobService _jobs = jobs;
  private readonly ILogger<QuestionGenerationJobWorker> _logger = logger;

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    await foreach (var jobId in _jobs.ReadQueueAsync(stoppingToken))
    {
      try
      {
        await _jobs.ProcessJobAsync(jobId, stoppingToken);
      }
      catch (OperationCanceledException)
      {
        break;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Unhandled question job worker error for {jobId}", jobId);
      }
    }
  }
}
