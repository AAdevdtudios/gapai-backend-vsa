using System.Collections.Concurrent;
using System.Threading.Channels;
using Core.Infrastructure.Analytics;
using Core.Shared.Contracts;

namespace Core.Infrastructure.Persistence.Reports;

public static class ReportJobStatuses
{
  public const string Pending = "pending";
  public const string Running = "running";
  public const string Completed = "completed";
  public const string Failed = "failed";
}

public sealed record ReportGenerationJobAccepted(
  Guid JobId,
  string Status,
  string Operation);

public sealed record ReportGenerationJobStatus(
  Guid JobId,
  string Operation,
  string Status,
  int Progress,
  string? Message,
  DateTimeOffset CreatedAtUtc,
  DateTimeOffset? CompletedAtUtc);

public sealed record ReportGenerationJobResult(
  Guid JobId,
  string Operation,
  string Status,
  ReportService.CreateReportResult? Report,
  string? Message);

internal sealed class ReportGenerationJobState
{
  public required Guid JobId { get; init; }
  public required Guid OwnerUserId { get; init; }
  public required string Operation { get; init; }
  public ReportService.CreateReportRequest? CreateRequest { get; init; }
  public ReportService.EditReportRequest? EditRequest { get; init; }
  public string Status { get; set; } = ReportJobStatuses.Pending;
  public int Progress { get; set; }
  public string? Message { get; set; }
  public ReportService.CreateReportResult? Report { get; set; }
  public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
  public DateTimeOffset? CompletedAtUtc { get; set; }
}

public sealed class ReportGenerationJobService
{
  private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>();
  private readonly ConcurrentDictionary<Guid, ReportGenerationJobState> _jobs = new();
  private readonly IServiceScopeFactory _scopeFactory;
  private readonly ILogger<ReportGenerationJobService> _logger;

  public ReportGenerationJobService(
    IServiceScopeFactory scopeFactory,
    ILogger<ReportGenerationJobService> logger)
  {
    _scopeFactory = scopeFactory;
    _logger = logger;
  }

  public async Task<ReportGenerationJobAccepted> EnqueueCreateAsync(
    CurrentUser actor,
    ReportService.CreateReportRequest request,
    CancellationToken ct)
  {
    var jobId = Guid.NewGuid();
    var state = new ReportGenerationJobState
    {
      JobId = jobId,
      OwnerUserId = actor.UserId,
      Operation = "create",
      CreateRequest = request,
      Status = ReportJobStatuses.Pending,
      Progress = 0,
      Message = "Queued"
    };

    _jobs[jobId] = state;
    await _queue.Writer.WriteAsync(jobId, ct);
    return new ReportGenerationJobAccepted(jobId, state.Status, state.Operation);
  }

  public async Task<ReportGenerationJobAccepted> EnqueueEditAsync(
    CurrentUser actor,
    ReportService.EditReportRequest request,
    CancellationToken ct)
  {
    var jobId = Guid.NewGuid();
    var state = new ReportGenerationJobState
    {
      JobId = jobId,
      OwnerUserId = actor.UserId,
      Operation = "edit",
      EditRequest = request,
      Status = ReportJobStatuses.Pending,
      Progress = 0,
      Message = "Queued"
    };

    _jobs[jobId] = state;
    await _queue.Writer.WriteAsync(jobId, ct);
    return new ReportGenerationJobAccepted(jobId, state.Status, state.Operation);
  }

  public bool TryGetStatus(CurrentUser actor, Guid jobId, out ReportGenerationJobStatus? status)
  {
    status = null;
    if (!_jobs.TryGetValue(jobId, out var state) || state.OwnerUserId != actor.UserId)
    {
      return false;
    }

    status = new ReportGenerationJobStatus(
      state.JobId,
      state.Operation,
      state.Status,
      state.Progress,
      state.Message,
      state.CreatedAtUtc,
      state.CompletedAtUtc);

    return true;
  }

  public bool TryGetResult(CurrentUser actor, Guid jobId, out ReportGenerationJobResult? result)
  {
    result = null;
    if (!_jobs.TryGetValue(jobId, out var state) || state.OwnerUserId != actor.UserId)
    {
      return false;
    }

    result = new ReportGenerationJobResult(
      state.JobId,
      state.Operation,
      state.Status,
      state.Report,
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

    state.Status = ReportJobStatuses.Running;
    state.Progress = 15;
    state.Message = state.Operation == "edit" ? "Updating report" : "Generating report";

    var maxAttempts = 2;
    var delay = TimeSpan.FromSeconds(1);

    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
      try
      {
        using var scope = _scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ReportService>();
        var activityLogService = scope.ServiceProvider.GetRequiredService<ActivityLogService>();
        var actor = new CurrentUser(state.OwnerUserId, string.Empty, "user");

        state.Progress = 45;
        state.Message = state.Operation == "edit" ? "Applying academic edits" : "Researching and drafting";

        (bool Success, string Message, ReportService.CreateReportResult? Data) outcome =
          state.Operation == "edit" && state.EditRequest is not null
            ? await service.EditAsync(actor, state.EditRequest, ct)
            : await service.CreateAsync(actor, state.CreateRequest!, ct);

        if (!outcome.Success || outcome.Data is null)
        {
          state.Message = outcome.Message;
          if (attempt < maxAttempts)
          {
            _logger.LogWarning("Report job {jobId} attempt {attempt} failed: {message}", jobId, attempt, outcome.Message);
            await Task.Delay(delay, ct);
            delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
            continue;
          }

          state.Status = ReportJobStatuses.Failed;
          state.Progress = 100;
          state.CompletedAtUtc = DateTimeOffset.UtcNow;
          await activityLogService.LogAsync(
            actor.UserId,
            "report-failed",
            "Report generation failed",
            outcome.Message,
            state.CreateRequest?.ProjectId ?? state.EditRequest?.ProjectId,
            ct: ct);
          return;
        }

        state.Report = outcome.Data;
        state.Status = ReportJobStatuses.Completed;
        state.Progress = 100;
        state.Message = "Completed";
        state.CompletedAtUtc = DateTimeOffset.UtcNow;
        return;
      }
      catch (OperationCanceledException)
      {
        throw;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Report job {jobId} failed on attempt {attempt}", jobId, attempt);
        state.Message = "Report generation failed";
        if (attempt < maxAttempts)
        {
          await Task.Delay(delay, ct);
          delay = TimeSpan.FromSeconds(delay.TotalSeconds * 2);
          continue;
        }

        state.Status = ReportJobStatuses.Failed;
        state.Progress = 100;
        state.CompletedAtUtc = DateTimeOffset.UtcNow;
        using var failureScope = _scopeFactory.CreateScope();
        var activityLogService = failureScope.ServiceProvider.GetRequiredService<ActivityLogService>();
        var actor = new CurrentUser(state.OwnerUserId, string.Empty, "user");
        await activityLogService.LogAsync(
          actor.UserId,
          "report-failed",
          "Report generation failed",
          state.Message,
          state.CreateRequest?.ProjectId ?? state.EditRequest?.ProjectId,
          ct: ct);
        return;
      }
    }
  }
}

public sealed class ReportGenerationJobWorker(
  ReportGenerationJobService jobs,
  ILogger<ReportGenerationJobWorker> logger) : BackgroundService
{
  private readonly ReportGenerationJobService _jobs = jobs;
  private readonly ILogger<ReportGenerationJobWorker> _logger = logger;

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
        _logger.LogError(ex, "Unhandled report job worker error for {jobId}", jobId);
      }
    }
  }
}
