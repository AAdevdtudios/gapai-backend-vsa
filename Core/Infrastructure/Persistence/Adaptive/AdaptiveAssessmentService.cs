using Core.Domain.Entities.Adaptive;
using Core.Infrastructure.Adaptive;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Core.Infrastructure.Persistence.Adaptive;

public sealed class AdaptiveAssessmentService(
  AppDbContext db,
  AnswerVerificationService verificationService,
  AdaptiveProgressEngine progressEngine,
  SubscriptionService subscriptionService,
  ActivityLogService activityLogService,
  AdaptiveLearningOptions adaptiveOptions)
{
  private readonly AppDbContext _db = db;
  private readonly AnswerVerificationService _verificationService = verificationService;
  private readonly AdaptiveProgressEngine _progressEngine = progressEngine;
  private readonly SubscriptionService _subscriptionService = subscriptionService;
  private readonly ActivityLogService _activityLogService = activityLogService;
  private readonly AdaptiveLearningOptions _adaptiveOptions = adaptiveOptions;

  public async Task<(bool Success, string Message, AdaptiveQuestionEvaluationResponse? Data)> EvaluateAsync(
    CurrentUser actor,
    AdaptiveEvaluateQuestionsRequest request,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == request.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    if (request.Attempts.Count == 0)
    {
      return (false, "At least one attempt is required.", null);
    }

    var lastEvalAt = await _db.AdaptiveProgressSignals
      .AsNoTracking()
      .Where(x =>
        x.OwnerUserId == actor.UserId &&
        x.ProjectId == request.ProjectId &&
        x.Source == AdaptiveSignalSource.AnswerVerification &&
        x.MetadataJson != null &&
        EF.Functions.ILike(x.MetadataJson, "%adaptive-batch-evaluation%"))
      .OrderByDescending(x => x.CreatedAtUtc)
      .Select(x => (DateTimeOffset?)x.CreatedAtUtc)
      .FirstOrDefaultAsync(ct);

    var cooldown = TimeSpan.FromSeconds(Math.Max(0, _adaptiveOptions.EvaluationCooldownSeconds));
    if (cooldown > TimeSpan.Zero && lastEvalAt.HasValue && (DateTimeOffset.UtcNow - lastEvalAt.Value) < cooldown)
    {
      return (false, "CooldownActive: Evaluation cooldown active. Please wait before submitting again.", null);
    }

    if (request.JobId.HasValue)
    {
      var jobIdFragment = request.JobId.Value.ToString();
      var alreadyEvaluated = await _db.AdaptiveProgressSignals
        .AsNoTracking()
        .AnyAsync(x =>
          x.OwnerUserId == actor.UserId &&
          x.ProjectId == request.ProjectId &&
          x.Source == AdaptiveSignalSource.AnswerVerification &&
          x.MetadataJson != null &&
          EF.Functions.ILike(x.MetadataJson, "%adaptive-batch-evaluation%") &&
          EF.Functions.ILike(x.MetadataJson, $"%{jobIdFragment}%"), ct);

      if (alreadyEvaluated)
      {
        return (false, "AlreadyEvaluated: This question set was already evaluated.", null);
      }
    }

    if (request.LibraryItemId.HasValue)
    {
      var libraryExists = await _db.LibraryItems.AsNoTracking()
        .AnyAsync(x => x.Id == request.LibraryItemId.Value && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
      if (!libraryExists)
      {
        return (false, "Library item not found.", null);
      }
    }

    var essayCount = request.Attempts.Count(x => string.Equals(x.Question.Type, AiQuestionTypes.Essay, StringComparison.OrdinalIgnoreCase));
    if (essayCount > 0)
    {
      var quota = await _subscriptionService.CheckEssayQuotaAsync(actor, essayCount, ct);
      if (!quota.Allowed)
      {
        return (false, quota.Error ?? "Essay quota exceeded.", null);
      }
    }

    var results = new List<AdaptiveQuestionEvaluationItem>(request.Attempts.Count);
    var signalRows = new List<(AdaptiveQuestionAttemptInput Attempt, VerifyAnswerResponse Verification, double DifficultyTolerance)>(request.Attempts.Count);
    var difficultyMap = await _verificationService.EstimateDifficultyToleranceMapAsync(
      request.Attempts.Select(x => x.Question).ToList(),
      ct);

    foreach (var item in request.Attempts)
    {
      var verifyReq = new VerifyAnswerRequest(
        item.Question,
        item.UserAnswer,
        request.ProjectId,
        request.LibraryItemId);

      var verification = await _verificationService.VerifyAsync(verifyReq, ct);
      var accuracy = verification.Score / 100.0;
      var aiTolerance = difficultyMap.TryGetValue(item.Question.Id, out var inferred)
        ? inferred
        : AdaptiveProgressEngine.DifficultyToTolerance(item.Question.Difficulty);
      var challengeBonus = aiTolerance >= 0.65 ? (accuracy * 0.1) : (accuracy * 0.02);
      var difficultyTolerance = Math.Clamp(aiTolerance + challengeBonus, 0, 1);

      signalRows.Add((item, verification, difficultyTolerance));

      results.Add(new AdaptiveQuestionEvaluationItem(
        item.Question.Id,
        item.Question.Type,
        item.Question.Difficulty,
        item.UserAnswer,
        verification.Correct,
        verification.Score,
        verification.Feedback));
    }

    var correctCount = results.Count(x => x.Correct);
    var correctRate = results.Count == 0 ? 0 : (double)correctCount / results.Count;
    var allowMasteryGain = correctRate >= 0.4;

    foreach (var row in signalRows)
    {
      var rawAccuracy = row.Verification.Score / 100.0;
      var masteryAccuracy = allowMasteryGain ? rawAccuracy : 0.0;
      var masteryDifficulty = allowMasteryGain ? row.DifficultyTolerance : 0.0;
      var masteryConsistency = allowMasteryGain ? rawAccuracy : 0.0;
      var engagement = allowMasteryGain ? 0.65 : 0.1;

      await _progressEngine.LogSignalAsync(
        actor,
        request.ProjectId,
        request.LibraryItemId,
        AdaptiveSignalSource.AnswerVerification,
        isMasterySignal: true,
        accuracy: masteryAccuracy,
        difficultyTolerance: masteryDifficulty,
        engagement: engagement,
        consistency: masteryConsistency,
        metadata: new
        {
          eventType = "adaptive-batch-evaluation",
          jobId = request.JobId,
          questionId = row.Attempt.Question.Id,
          questionType = row.Attempt.Question.Type,
          difficulty = row.Attempt.Question.Difficulty,
          score = row.Verification.Score,
          correct = row.Verification.Correct,
          correctRate,
          masterySuppressed = !allowMasteryGain
        },
        ct);
    }

    var avgScore = Math.Round(results.Average(x => x.Score), 2);
    var progress = await _progressEngine.CalculateAndSnapshotAsync(actor, request.ProjectId, ct);

    await _activityLogService.LogAsync(
      actor.UserId,
      "questions-solved",
      "Solved questions",
      $"{correctCount}/{results.Count} correct, average score {avgScore}",
      request.ProjectId,
      request.LibraryItemId,
      results.Count,
      isStudyActivity: true,
      ct: ct);

    return (true, "OK", new AdaptiveQuestionEvaluationResponse(
      request.ProjectId,
      request.LibraryItemId,
      results.Count,
      correctCount,
      avgScore,
      results,
      progress));
  }

  public async Task<(bool Success, string Message, AdaptiveProgressReportResponse? Data)> GetProgressReportAsync(
    CurrentUser actor,
    Guid projectId,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var current = await _progressEngine.CalculateAndSnapshotAsync(actor, projectId, ct);
    var since = DateTimeOffset.UtcNow.AddDays(-30);

    var recentSignals = await _db.AdaptiveProgressSignals
      .AsNoTracking()
      .Where(x =>
        x.OwnerUserId == actor.UserId &&
        x.ProjectId == projectId &&
        x.Source == AdaptiveSignalSource.AnswerVerification &&
        x.CreatedAtUtc >= since)
      .ToListAsync(ct);

    var recentSnapshots = await _db.AdaptiveProgressSnapshots
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId && x.ProjectId == projectId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Take(10)
      .Select(x => new AdaptiveProgressResult(
        x.ModelVersion,
        x.ProgressScore,
        (int)Math.Round(x.ProgressScore, MidpointRounding.AwayFromZero),
        x.ActivityComponent,
        x.MasteryComponent,
        x.ContributingSignalsCount,
        x.CreatedAtUtc))
      .ToListAsync(ct);

    var parsed = recentSignals
      .Select(ParseVerificationSignal)
      .Where(x => x.HasValue)
      .Select(x => x!.Value)
      .ToList();

    var totalAnswers = parsed.Count;
    var correct = parsed.Count(x => x.Correct);
    var average = totalAnswers == 0 ? 0 : Math.Round(parsed.Average(x => x.Score), 2);

    return (true, "OK", new AdaptiveProgressReportResponse(
      projectId,
      current,
      totalAnswers,
      average,
      correct,
      totalAnswers,
      recentSnapshots));
  }

  private static (int Score, bool Correct)? ParseVerificationSignal(AdaptiveProgressSignal signal)
  {
    try
    {
      if (string.IsNullOrWhiteSpace(signal.MetadataJson))
      {
        return null;
      }

      using var doc = JsonDocument.Parse(signal.MetadataJson);
      var root = doc.RootElement;

      if (!root.TryGetProperty("score", out var scoreNode))
      {
        return null;
      }

      var score = scoreNode.GetInt32();
      var correct = root.TryGetProperty("correct", out var correctNode) && correctNode.GetBoolean();
      return (Math.Clamp(score, 0, 100), correct);
    }
    catch
    {
      return null;
    }
  }
}
