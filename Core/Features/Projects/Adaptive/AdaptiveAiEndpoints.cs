using Core.Infrastructure;
using Core.Infrastructure.Persistence.Adaptive;
using Core.Infrastructure.Persistence.Ai;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Projects.Adaptive;

public sealed class SubmitAdaptiveQuestionsEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<SubmitAdaptiveQuestionsRequest, AdaptiveQuestionSubmissionResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Post("/projects/{projectId:guid}/adaptive/questions");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(SubmitAdaptiveQuestionsRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.SubmitAdaptiveQuestionJobAsync(actor, req.ProjectId, new AdaptiveQuestionRequest(
      req.NumberOfQuestions,
      req.FocusArea,
      req.AdditionalInstructions,
      req.SourceMode,
      req.LibraryItemId), ct);

    if (!result.Success || result.Data is null)
    {
      if (result.Message.StartsWith("CooldownActive", StringComparison.OrdinalIgnoreCase))
      {
        HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
      }
      else
      {
        HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      }
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
    await HttpContext.Response.WriteAsJsonAsync(result.Data, ct);
  }
}

public sealed class AdaptiveQuestionJobStatusEndpoint(AppDbContext db, QuestionGenerationJobService jobs)
  : Endpoint<AdaptiveQuestionJobRequest, QuestionGenerationJobStatus>
{
  private readonly AppDbContext _db = db;
  private readonly QuestionGenerationJobService _jobs = jobs;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/questions/status/{jobId:guid}");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveQuestionJobRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var projectExists = await _db.ProjectItems.AsNoTracking().AnyAsync(x => x.Id == req.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Project not found", ct: ct);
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

public sealed class AdaptiveQuestionJobResultEndpoint(AppDbContext db, QuestionGenerationJobService jobs)
  : Endpoint<AdaptiveQuestionJobRequest, QuestionGenerationJobResult>
{
  private readonly AppDbContext _db = db;
  private readonly QuestionGenerationJobService _jobs = jobs;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/questions/result/{jobId:guid}");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveQuestionJobRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var projectExists = await _db.ProjectItems.AsNoTracking().AnyAsync(x => x.Id == req.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Project not found", ct: ct);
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

public sealed class AdaptiveChatEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<AdaptiveChatEndpointRequest, AdaptiveChatResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Post("/projects/{projectId:guid}/adaptive/chat");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveChatEndpointRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.SendAdaptiveChatAsync(actor, req.ProjectId, new AdaptiveChatRequest(req.LibraryItemId, req.SessionId, req.Message!, req.AiTier, req.IncludeWeb), ct);

    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveChatProvidersEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<AdaptiveProgressRequest, AdaptiveChatProvidersResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/chat/ais");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveProgressRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.ListAccessibleChatProvidersAsync(actor, req.ProjectId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveChatSessionsEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<AdaptiveProgressRequest, AdaptiveChatSessionsResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/chat/sessions");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveProgressRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.ListChatSessionsAsync(actor, req.ProjectId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveChatLibrariesEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<AdaptiveProgressRequest, AdaptiveChatLibrariesResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/chat/libraries");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveProgressRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.ListChatLibrariesAsync(actor, req.ProjectId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveChatMessagesEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<AdaptiveChatMessagesRequest, AdaptiveChatMessagesResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/chat/sessions/{sessionId:guid}/messages");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveChatMessagesRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.ListChatMessagesAsync(actor, req.ProjectId, req.SessionId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveDeleteChatSessionEndpoint(AdaptiveProjectOrchestrationService orchestrator)
  : Endpoint<AdaptiveDeleteChatSessionRequest, AdaptiveDeleteChatSessionResponse>
{
  private readonly AdaptiveProjectOrchestrationService _orchestrator = orchestrator;

  public override void Configure()
  {
    Delete("/projects/{projectId:guid}/adaptive/chat/sessions/{sessionId:guid}");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveDeleteChatSessionRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _orchestrator.DeleteChatSessionAsync(actor, req.ProjectId, req.SessionId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveProgressEndpoint(AdaptiveProgressEngine engine, AppDbContext db)
  : Endpoint<AdaptiveProgressRequest, AdaptiveProgressResult>
{
  private readonly AdaptiveProgressEngine _engine = engine;
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/progress");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveProgressRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var projectExists = await _db.ProjectItems.AsNoTracking().AnyAsync(x => x.Id == req.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Project not found", ct: ct);
      return;
    }

    var score = await _engine.CalculateAndSnapshotAsync(actor, req.ProjectId, ct);
    await Send.OkAsync(score, cancellation: ct);
  }
}

public sealed class AdaptiveEvaluateQuestionsEndpoint(AdaptiveAssessmentService assessmentService)
  : Endpoint<AdaptiveEvaluateQuestionsEndpointRequest, AdaptiveQuestionEvaluationResponse>
{
  private readonly AdaptiveAssessmentService _assessmentService = assessmentService;

  public override void Configure()
  {
    Post("/projects/{projectId:guid}/adaptive/questions/evaluate");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveEvaluateQuestionsEndpointRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _assessmentService.EvaluateAsync(actor, new AdaptiveEvaluateQuestionsRequest(
      req.ProjectId,
      req.LibraryItemId,
      req.Attempts,
      req.JobId), ct);

    if (!result.Success || result.Data is null)
    {
      if (result.Message.StartsWith("CooldownActive", StringComparison.OrdinalIgnoreCase))
      {
        HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
      }
      else if (result.Message.StartsWith("AlreadyEvaluated", StringComparison.OrdinalIgnoreCase))
      {
        HttpContext.Response.StatusCode = StatusCodes.Status409Conflict;
      }
      else
      {
        HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      }
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class AdaptiveProgressReportEndpoint(AdaptiveAssessmentService assessmentService)
  : Endpoint<AdaptiveProgressRequest, AdaptiveProgressReportResponse>
{
  private readonly AdaptiveAssessmentService _assessmentService = assessmentService;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/adaptive/progress/report");
    Roles("user", "admin");
    Tags("Adaptive");
  }

  public override async Task HandleAsync(AdaptiveProgressRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var result = await _assessmentService.GetProgressReportAsync(actor, req.ProjectId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, cancellation: ct);
  }
}

public sealed class SubmitAdaptiveQuestionsRequest
{
  public Guid ProjectId { get; init; }
  public int NumberOfQuestions { get; init; }
  public string? FocusArea { get; init; }
  public string? AdditionalInstructions { get; init; }
  public string? SourceMode { get; init; }
  public Guid? LibraryItemId { get; init; }
}

public sealed class SubmitAdaptiveQuestionsValidator : Validator<SubmitAdaptiveQuestionsRequest>
{
  public SubmitAdaptiveQuestionsValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.NumberOfQuestions).Must(x => x is 5 or 10 or 15 or 20 or 25 or 30);
    RuleFor(x => x.SourceMode)
      .Must(x => string.IsNullOrWhiteSpace(x) || x.Equals("single", StringComparison.OrdinalIgnoreCase) || x.Equals("random", StringComparison.OrdinalIgnoreCase))
      .WithMessage("sourceMode must be 'single' or 'random'.");
    RuleFor(x => x)
      .Must(x => !string.Equals(x.SourceMode, "single", StringComparison.OrdinalIgnoreCase) || (x.LibraryItemId.HasValue && x.LibraryItemId.Value != Guid.Empty))
      .WithMessage("libraryItemId is required when sourceMode is 'single'.");
  }
}

public sealed class AdaptiveQuestionJobRequest
{
  public Guid ProjectId { get; init; }
  public Guid JobId { get; init; }
}

public sealed class AdaptiveQuestionJobValidator : Validator<AdaptiveQuestionJobRequest>
{
  public AdaptiveQuestionJobValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.JobId).NotEmpty();
  }
}

public sealed class AdaptiveChatEndpointRequest
{
  public Guid ProjectId { get; init; }
  public Guid? LibraryItemId { get; init; }
  public Guid? SessionId { get; init; }
  public string? Message { get; init; }
  public string? AiTier { get; init; }
  public bool IncludeWeb { get; init; } = true;
}

public sealed class AdaptiveChatValidator : Validator<AdaptiveChatEndpointRequest>
{
  public AdaptiveChatValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.Message).NotEmpty().MaximumLength(4000);
    When(x => !string.IsNullOrWhiteSpace(x.AiTier), () =>
    {
      RuleFor(x => x.AiTier!).MaximumLength(64);
    });
  }
}

public sealed class AdaptiveProgressRequest
{
  public Guid ProjectId { get; init; }
}

public sealed class AdaptiveProgressValidator : Validator<AdaptiveProgressRequest>
{
  public AdaptiveProgressValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
  }
}

public sealed class AdaptiveChatMessagesRequest
{
  public Guid ProjectId { get; init; }
  public Guid SessionId { get; init; }
}

public sealed class AdaptiveChatMessagesValidator : Validator<AdaptiveChatMessagesRequest>
{
  public AdaptiveChatMessagesValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.SessionId).NotEmpty();
  }
}

public sealed class AdaptiveDeleteChatSessionRequest
{
  public Guid ProjectId { get; init; }
  public Guid SessionId { get; init; }
}

public sealed class AdaptiveDeleteChatSessionValidator : Validator<AdaptiveDeleteChatSessionRequest>
{
  public AdaptiveDeleteChatSessionValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.SessionId).NotEmpty();
  }
}

public sealed class AdaptiveEvaluateQuestionsEndpointRequest
{
  public Guid ProjectId { get; init; }
  public Guid? LibraryItemId { get; init; }
  public Guid? JobId { get; init; }
  public IReadOnlyList<AdaptiveQuestionAttemptInput> Attempts { get; init; } = Array.Empty<AdaptiveQuestionAttemptInput>();
}

public sealed class AdaptiveEvaluateQuestionsValidator : Validator<AdaptiveEvaluateQuestionsEndpointRequest>
{
  public AdaptiveEvaluateQuestionsValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.Attempts).NotEmpty().Must(x => x.Count <= 100);
    RuleForEach(x => x.Attempts).Must(x => x.Question is not null && !string.IsNullOrWhiteSpace(x.UserAnswer));
    When(x => x.JobId.HasValue, () =>
    {
      RuleFor(x => x.JobId).NotEmpty();
    });
  }
}
