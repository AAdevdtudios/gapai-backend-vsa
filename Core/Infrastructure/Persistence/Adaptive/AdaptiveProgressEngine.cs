using System.Text.Json;
using Core.Domain.Entities.Adaptive;
using Core.Infrastructure.Adaptive;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Adaptive;

public sealed class AdaptiveProgressEngine(AppDbContext db, AdaptiveLearningOptions options)
{
  private readonly AppDbContext _db = db;
  private readonly AdaptiveLearningOptions _options = options;

  public async Task LogSignalAsync(
    CurrentUser actor,
    Guid? projectId,
    Guid? libraryItemId,
    AdaptiveSignalSource source,
    bool isMasterySignal,
    double accuracy,
    double difficultyTolerance,
    double engagement,
    double consistency,
    object? metadata,
    CancellationToken ct = default)
  {
    var signal = new AdaptiveProgressSignal
    {
      OwnerUserId = actor.UserId,
      ProjectId = projectId,
      LibraryItemId = libraryItemId,
      Source = source,
      IsMasterySignal = isMasterySignal,
      AccuracyScore = Clamp01(accuracy),
      DifficultyToleranceScore = Clamp01(difficultyTolerance),
      EngagementScore = Clamp01(engagement),
      ConsistencyScore = Clamp01(consistency),
      MetadataJson = metadata is null ? "{}" : JsonSerializer.Serialize(metadata),
      CreatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.Set<AdaptiveProgressSignal>().AddAsync(signal, ct);
    await _db.SaveChangesAsync(ct);
  }

  public async Task<AdaptiveProgressResult> CalculateAndSnapshotAsync(CurrentUser actor, Guid? projectId, CancellationToken ct = default)
  {
    var now = DateTimeOffset.UtcNow;
    var windowStart = now.AddDays(-_options.SignalWindowDays);

    var query = _db.Set<AdaptiveProgressSignal>()
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId && x.CreatedAtUtc >= windowStart);

    if (projectId.HasValue)
    {
      query = query.Where(x => x.ProjectId == projectId.Value);
    }

    var signals = await query.ToListAsync(ct);

    var progress = ComputeProgress(signals, now);

    var weightsJson = JsonSerializer.Serialize(new
    {
      _options.ActivityWeight,
      _options.MasteryWeight,
      _options.AccuracyWeight,
      _options.DifficultyToleranceWeight,
      _options.ConsistencyWeight,
      _options.SignalWindowDays,
      _options.DecayLambdaPerDay
    });

    var snapshot = new AdaptiveProgressSnapshot
    {
      OwnerUserId = actor.UserId,
      ProjectId = projectId,
      ModelVersion = _options.ProgressModelVersion,
      ProgressScore = progress.ProgressScore,
      ActivityComponent = progress.ActivityComponent,
      MasteryComponent = progress.MasteryComponent,
      WeightsJson = weightsJson,
      SignalWindowDays = _options.SignalWindowDays,
      DecayLambdaPerDay = _options.DecayLambdaPerDay,
      ContributingSignalsCount = progress.ContributingSignalsCount,
      CreatedAtUtc = now
    };

    await _db.Set<AdaptiveProgressSnapshot>().AddAsync(snapshot, ct);
    await _db.SaveChangesAsync(ct);

    return new AdaptiveProgressResult(
      _options.ProgressModelVersion,
      progress.ProgressScore,
      (int)Math.Round(progress.ProgressScore, MidpointRounding.AwayFromZero),
      progress.ActivityComponent,
      progress.MasteryComponent,
      progress.ContributingSignalsCount,
      now);
  }

  private (double ProgressScore, double ActivityComponent, double MasteryComponent, int ContributingSignalsCount) ComputeProgress(
    IReadOnlyList<AdaptiveProgressSignal> signals,
    DateTimeOffset now)
  {
    if (signals.Count == 0)
    {
      return (0, 0, 0, 0);
    }

    var weightedSignals = signals.Select(s => new
    {
      Signal = s,
      DecayWeight = Math.Exp(-_options.DecayLambdaPerDay * Math.Max(0, (now - s.CreatedAtUtc).TotalDays))
    }).ToList();

    var mastery = weightedSignals.Where(x => x.Signal.IsMasterySignal).ToList();
    var activity = weightedSignals.Where(x => !x.Signal.IsMasterySignal).ToList();

    var masteryWeighted = mastery.Select(x => new
    {
      x.Signal,
      x.DecayWeight,
      InformationGain = DifficultyInformationGain(x.Signal.DifficultyToleranceScore),
      Band = DifficultyBand(x.Signal.DifficultyToleranceScore)
    }).ToList();

    var accuracyScore = WeightedMean(masteryWeighted.Select(x => (x.Signal.AccuracyScore, x.DecayWeight * x.InformationGain)));
    var difficultyScore = WeightedMean(mastery.Select(x => (x.Signal.DifficultyToleranceScore, x.DecayWeight)));
    var consistencyScore = WeightedMean(masteryWeighted.Select(x => (x.Signal.ConsistencyScore, x.DecayWeight * x.InformationGain)));

    var rawMasteryComponent =
      (_options.AccuracyWeight * accuracyScore) +
      (_options.DifficultyToleranceWeight * difficultyScore) +
      (_options.ConsistencyWeight * consistencyScore);

    var diversity = masteryWeighted.Count == 0
      ? 0
      : masteryWeighted.Select(x => x.Band).Distinct().Count() / 3.0;

    var totalMasteryDecay = masteryWeighted.Sum(x => x.DecayWeight);
    var challengeDecay = masteryWeighted
      .Where(x => x.Band is DifficultyTier.Medium or DifficultyTier.Hard)
      .Sum(x => x.DecayWeight);
    var challengeExposure = totalMasteryDecay <= 0 ? 0 : challengeDecay / totalMasteryDecay;

    var diversityGate = 0.7 + (0.3 * Clamp01(diversity));
    var challengeGate = 0.65 + (0.35 * Clamp01(challengeExposure / 0.6));
    var confidenceGate = 0.55 + (0.45 * (1 - Math.Exp(-masteryWeighted.Count / 18.0)));

    var masteryComponent = rawMasteryComponent * diversityGate * challengeGate * confidenceGate;

    var engagementSignalScore = WeightedMean(weightedSignals.Select(x => (x.Signal.EngagementScore, x.DecayWeight)));
    var recentActivityCount = activity.Count(x => x.Signal.CreatedAtUtc >= now.AddDays(-30));
    var frequencyScore = Clamp01(recentActivityCount / 20.0);
    var activityComponent = (0.7 * frequencyScore) + (0.3 * engagementSignalScore);

    var progress = 100.0 * ((_options.ActivityWeight * activityComponent) + (_options.MasteryWeight * masteryComponent));
    progress = Math.Round(Math.Clamp(progress, 0, 100), 2);

    return (progress, Math.Round(activityComponent, 4), Math.Round(masteryComponent, 4), signals.Count);
  }

  private static double WeightedMean(IEnumerable<(double Value, double Weight)> values)
  {
    var list = values.ToList();
    if (list.Count == 0)
    {
      return 0;
    }

    var totalWeight = list.Sum(x => x.Weight);
    if (totalWeight <= 0)
    {
      return 0;
    }

    return list.Sum(x => x.Value * x.Weight) / totalWeight;
  }

  private static double Clamp01(double value)
    => Math.Clamp(value, 0, 1);

  private static double DifficultyInformationGain(double difficultyTolerance)
  {
    var tier = DifficultyBand(difficultyTolerance);
    return tier switch
    {
      DifficultyTier.Easy => 0.25,
      DifficultyTier.Medium => 0.7,
      DifficultyTier.Hard => 1.0,
      _ => 0.4
    };
  }

  private static DifficultyTier DifficultyBand(double difficultyTolerance)
  {
    if (difficultyTolerance >= 0.8) return DifficultyTier.Hard;
    if (difficultyTolerance >= 0.55) return DifficultyTier.Medium;
    return DifficultyTier.Easy;
  }

  private enum DifficultyTier
  {
    Easy = 0,
    Medium = 1,
    Hard = 2
  }

  public static double DifficultyToTolerance(string difficulty)
  {
    return difficulty.Trim().ToLowerInvariant() switch
    {
      "easy" => 0.35,
      "medium" => 0.65,
      "hard" => 0.9,
      _ => 0.5
    };
  }
}
