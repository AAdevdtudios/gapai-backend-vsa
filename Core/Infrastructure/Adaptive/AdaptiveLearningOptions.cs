namespace Core.Infrastructure.Adaptive;

public sealed class AdaptiveLearningOptions
{
  public const string SectionName = "AdaptiveLearning";

  public bool SuspendDirectAiRoutes { get; set; } = true;
  public string ProgressModelVersion { get; set; } = "adaptive-progress-v2";
  public int SignalWindowDays { get; set; } = 90;
  public double DecayLambdaPerDay { get; set; } = 0.03;

  public double ActivityWeight { get; set; } = 0.2;
  public double MasteryWeight { get; set; } = 0.8;

  public double AccuracyWeight { get; set; } = 0.45;
  public double DifficultyToleranceWeight { get; set; } = 0.35;
  public double ConsistencyWeight { get; set; } = 0.20;

  public int EvaluationCooldownSeconds { get; set; } = 45;
  public int QuestionGenerationCooldownSeconds { get; set; } = 15;
}
