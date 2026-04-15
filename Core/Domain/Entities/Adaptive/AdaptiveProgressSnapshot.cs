namespace Core.Domain.Entities.Adaptive;

public sealed class AdaptiveProgressSnapshot
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public Guid? ProjectId { get; set; }

  public required string ModelVersion { get; set; }
  public double ProgressScore { get; set; }
  public double ActivityComponent { get; set; }
  public double MasteryComponent { get; set; }

  public required string WeightsJson { get; set; }
  public int SignalWindowDays { get; set; }
  public double DecayLambdaPerDay { get; set; }
  public int ContributingSignalsCount { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
