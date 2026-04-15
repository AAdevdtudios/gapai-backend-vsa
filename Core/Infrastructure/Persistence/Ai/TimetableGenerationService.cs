using Core.Infrastructure.Persistence.Ai.Scheduling;
using Core.Shared.Contracts;

namespace Core.Infrastructure.Persistence.Ai;

public sealed class TimetableGenerationService(
  ConstraintTimetableScheduler scheduler,
  ILogger<TimetableGenerationService> logger)
{
  private readonly ConstraintTimetableScheduler _scheduler = scheduler;
  private readonly ILogger<TimetableGenerationService> _logger = logger;

  public Task<TimetableResponse?> GenerateTimetableAsync(
    CurrentUser actor,
    GenerateTimetableRequest request,
    CancellationToken ct = default)
  {
    try
    {
      if (!_scheduler.TryBuild(request, out var schedule, out var report, out var failureReason))
      {
        _logger.LogWarning(
          "Timetable generation failed for user {userId}. Reason: {reason}. Metrics: valid={isValid}, failedRules={failedRules}, repairs={repairs}",
          actor.UserId,
          failureReason,
          report.IsValid,
          report.FailedRules,
          report.RepairAttempts);

        return Task.FromResult<TimetableResponse?>(null);
      }

      _logger.LogInformation(
        "Timetable generated for user {userId}. Metrics: valid={isValid}, days={days}, failedRules={failedRules}, allocationDeviation={deviation}%, repairs={repairs}",
        actor.UserId,
        report.IsValid,
        report.DaysValidated,
        report.FailedRules,
        report.AllocationDeviationPercent,
        report.RepairAttempts);

      var notes =
        $"Deterministic constraint scheduler used. Validation={report.IsValid}; FailedRules={report.FailedRules}; AllocationDeviation={report.AllocationDeviationPercent}%";

      return Task.FromResult<TimetableResponse?>(new TimetableResponse(schedule, notes, report));
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to generate timetable for user {userId}", actor.UserId);
      return Task.FromResult<TimetableResponse?>(null);
    }
  }
}
