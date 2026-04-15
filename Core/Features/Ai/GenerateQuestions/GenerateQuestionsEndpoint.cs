using Core.Infrastructure.Adaptive;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Ai.GenerateQuestions;

public sealed class GenerateQuestionsEndpoint(
  QuestionGenerationJobService jobs,
  AdaptiveLearningOptions adaptiveOptions,
  SubscriptionService subscriptionService)
  : Endpoint<GenerateQuestionsRequest, QuestionGenerationJobAccepted>
{
  private readonly QuestionGenerationJobService _jobs = jobs;
  private readonly AdaptiveLearningOptions _adaptiveOptions = adaptiveOptions;
  private readonly SubscriptionService _subscriptionService = subscriptionService;

  public override void Configure()
  {
    Post("/api/ai/questions");
    Roles("user", "admin");
    Tags("Ai");
  }

  public override async Task HandleAsync(GenerateQuestionsRequest req, CancellationToken ct)
  {
    if (Core.Features.Ai.DirectAiRouteGuard.IsDirectRouteBlocked(_adaptiveOptions))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status410Gone;
      await HttpContext.WriteErrorAsync("Direct question generation endpoint is temporarily suspended.", ct: ct);
      return;
    }

    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var quota = await _subscriptionService.CheckQuestionQuotaAsync(actor, req.NumberOfQuestions, ct);
    if (!quota.Allowed)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await HttpContext.WriteErrorAsync(quota.Error ?? "Question quota exceeded.", ct: ct);
      return;
    }

    var accepted = await _jobs.EnqueueAsync(actor, req, ct);
    HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
    await HttpContext.Response.WriteAsJsonAsync(accepted, ct);
  }
}

public sealed class GenerateQuestionsValidator : Validator<GenerateQuestionsRequest>
{
  public GenerateQuestionsValidator()
  {
    RuleFor(x => x.LibraryItemId).NotEmpty();
    RuleFor(x => x.NumberOfQuestions).Must(x => x is 5 or 10 or 15 or 20 or 25 or 30);

    RuleFor(x => x.QuestionType)
      .NotEmpty()
      .Must(x => AiQuestionTypes.Allowed.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("questionType must be one of: multiple-choice, short-answer, essay, mixed.");

    RuleFor(x => x.Difficulty)
      .NotEmpty()
      .Must(x => AiQuestionDifficulties.Allowed.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("difficulty must be one of: easy, medium, hard, mixed.");
  }
}
