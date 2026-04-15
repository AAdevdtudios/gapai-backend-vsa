namespace Core.Domain.Entities.Adaptive;

public enum AdaptiveSignalSource
{
  AnswerVerification = 0,
  QuestionGeneration = 1,
  ChatInteraction = 2,
  System = 3
}

public sealed class AdaptiveProgressSignal
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public Guid? ProjectId { get; set; }
  public Guid? LibraryItemId { get; set; }
  public AdaptiveSignalSource Source { get; set; } = AdaptiveSignalSource.System;

  public bool IsMasterySignal { get; set; }
  public double AccuracyScore { get; set; }
  public double DifficultyToleranceScore { get; set; }
  public double EngagementScore { get; set; }
  public double ConsistencyScore { get; set; }

  public string MetadataJson { get; set; } = "{}";
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
