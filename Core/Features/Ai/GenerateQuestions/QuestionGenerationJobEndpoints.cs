using Core.Infrastructure.Adaptive;
using Core.Infrastructure.Persistence.Ai;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Ai.GenerateQuestions;

public sealed class GetQuestionGenerationStatusEndpoint(QuestionGenerationJobService jobs, AdaptiveLearningOptions adaptiveOptions)
  : Endpoint<GetQuestionJobRequest, QuestionGenerationJobStatus>
{
  private readonly QuestionGenerationJobService _jobs = jobs;
  private readonly AdaptiveLearningOptions _adaptiveOptions = adaptiveOptions;

  public override void Configure()
  {
    Get("/api/ai/questions/status/{jobId:guid}");
    Roles("user", "admin");
    Tags("Ai");
  }

  public override async Task HandleAsync(GetQuestionJobRequest req, CancellationToken ct)
  {
    if (Core.Features.Ai.DirectAiRouteGuard.IsDirectRouteBlocked(_adaptiveOptions))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status410Gone;
      await HttpContext.WriteErrorAsync("Direct question job status endpoint is temporarily suspended.", ct: ct);
      return;
    }

    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    if (!_jobs.TryGetStatus(actor, req.JobId, out var status) || status is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Job not found", ct: ct);
      return;
    }

    await Send.OkAsync(status, cancellation: ct);
  }
}

public sealed class GetQuestionGenerationResultEndpoint(QuestionGenerationJobService jobs, AdaptiveLearningOptions adaptiveOptions)
  : Endpoint<GetQuestionJobRequest, QuestionGenerationJobResult>
{
  private readonly QuestionGenerationJobService _jobs = jobs;
  private readonly AdaptiveLearningOptions _adaptiveOptions = adaptiveOptions;

  public override void Configure()
  {
    Get("/api/ai/questions/result/{jobId:guid}");
    Roles("user", "admin");
    Tags("Ai");
  }

  public override async Task HandleAsync(GetQuestionJobRequest req, CancellationToken ct)
  {
    if (Core.Features.Ai.DirectAiRouteGuard.IsDirectRouteBlocked(_adaptiveOptions))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status410Gone;
      await HttpContext.WriteErrorAsync("Direct question job result endpoint is temporarily suspended.", ct: ct);
      return;
    }

    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    if (!_jobs.TryGetResult(actor, req.JobId, out var result) || result is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Job not found", ct: ct);
      return;
    }

    if (result.Status is QuestionJobStatuses.Pending or QuestionJobStatuses.Running)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
      await HttpContext.Response.WriteAsJsonAsync(result, ct);
      return;
    }

    await Send.OkAsync(result, cancellation: ct);
  }
}

public sealed class GetQuestionJobRequest
{
  public Guid JobId { get; init; }
}

public sealed class GetQuestionJobValidator : Validator<GetQuestionJobRequest>
{
  public GetQuestionJobValidator()
  {
    RuleFor(x => x.JobId).NotEmpty();
  }
}
