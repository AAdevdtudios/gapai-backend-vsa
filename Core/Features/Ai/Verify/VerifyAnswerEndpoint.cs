using Core.Domain.Entities.Adaptive;
using Core.Infrastructure.Persistence.Adaptive;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Ai.Verify;

public sealed class VerifyAnswerEndpoint(
  AnswerVerificationService verificationService,
  AdaptiveProgressEngine progressEngine,
  SubscriptionService subscriptionService)
  : Endpoint<VerifyAnswerRequest, VerifyAnswerResponse>
{
  private readonly AnswerVerificationService _verificationService = verificationService;
  private readonly AdaptiveProgressEngine _progressEngine = progressEngine;
  private readonly SubscriptionService _subscriptionService = subscriptionService;

  public override void Configure()
  {
    Post("/api/ai/questions/verify");
    Roles("user", "admin");
    Tags("Ai");
  }

  public override async Task HandleAsync(VerifyAnswerRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    if (string.Equals(req.Question.Type, AiQuestionTypes.Essay, StringComparison.OrdinalIgnoreCase))
    {
      var quota = await _subscriptionService.CheckEssayQuotaAsync(actor, 1, ct);
      if (!quota.Allowed)
      {
        HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
        await HttpContext.WriteErrorAsync(quota.Error ?? "Essay quota exceeded.", ct: ct);
        return;
      }
    }

    var result = await _verificationService.VerifyAsync(req, ct);

    var accuracy = result.Score / 100.0;
    var difficultyTolerance = AdaptiveProgressEngine.DifficultyToTolerance(req.Question.Difficulty);
    await _progressEngine.LogSignalAsync(
      actor,
      req.ProjectId,
      req.LibraryItemId,
      AdaptiveSignalSource.AnswerVerification,
      isMasterySignal: true,
      accuracy: accuracy,
      difficultyTolerance: difficultyTolerance,
      engagement: 0.6,
      consistency: accuracy,
      metadata: new
      {
        eventType = "answer-verified",
        questionType = req.Question.Type,
        difficulty = req.Question.Difficulty,
        score = result.Score,
        correct = result.Correct
      },
      ct);

    await Send.OkAsync(result, cancellation: ct);
  }
}

public sealed class VerifyAnswerValidator : Validator<VerifyAnswerRequest>
{
  public VerifyAnswerValidator()
  {
    RuleFor(x => x.UserAnswer).NotEmpty();
    RuleFor(x => x.Question.Type)
      .NotEmpty()
      .Must(t => t is AiQuestionTypes.MultipleChoice or AiQuestionTypes.ShortAnswer or AiQuestionTypes.Essay);
  }
}
