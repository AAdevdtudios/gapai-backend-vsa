using Core.Infrastructure;
using Core.Infrastructure.Persistence.Reports;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Projects.Reports;

public sealed class CreateProjectReportEndpoint(ReportGenerationJobService jobs)
  : Endpoint<CreateProjectReportRequest, ReportGenerationJobAccepted>
{
  private readonly ReportGenerationJobService _jobs = jobs;

  public override void Configure()
  {
    Post("/projects/{projectId:guid}/reports");
    Roles("user", "admin");
    Tags("Reports");
  }

  public override async Task HandleAsync(CreateProjectReportRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var projectId = Route<Guid>("projectId");
    var accepted = await _jobs.EnqueueCreateAsync(actor, new ReportService.CreateReportRequest(
      projectId,
      req.Topic!.Trim(),
      req.Instructions?.Trim(),
      req.Objective?.Trim(),
      req.ReportType?.Trim(),
      req.Level?.Trim(),
      req.Sections,
      req.Context?.Trim(),
      req.Tone?.Trim(),
      req.Depth?.Trim(),
      req.IncludeRecommendations,
      req.IncludeReferences,
      req.MaxWords,
      req.StrictCompletion,
      req.CitationMode?.Trim(),
      req.AvoidRepetition,
      req.AiTier?.Trim(),
      req.SourcePolicy?.Trim(),
      req.PreferredDomains,
      req.RestrictedDomains,
      req.LibraryItemId,
      req.Urls,
      req.IncludeWeb), ct);

    HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
    await HttpContext.Response.WriteAsJsonAsync(accepted, ct);
  }
}

public sealed class GetProjectReportEndpoint(ReportService reportService)
  : Endpoint<GetProjectReportRequest, ReportService.GetReportResult>
{
  private readonly ReportService _reportService = reportService;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/reports/{reportId:guid}");
    Roles("user", "admin");
    Tags("Reports");
  }

  public override async Task HandleAsync(GetProjectReportRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _reportService.GetAsync(actor, req.ProjectId, req.ReportId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class EditProjectReportEndpoint(ReportGenerationJobService jobs)
  : Endpoint<EditProjectReportRequest, ReportGenerationJobAccepted>
{
  private readonly ReportGenerationJobService _jobs = jobs;

  public override void Configure()
  {
    Post("/projects/{projectId:guid}/reports/{reportId:guid}/edit");
    Roles("user", "admin");
    Tags("Reports");
  }

  public override async Task HandleAsync(EditProjectReportRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var accepted = await _jobs.EnqueueEditAsync(actor, new ReportService.EditReportRequest(
      req.ProjectId,
      req.ReportId,
      req.Instruction!.Trim()), ct);

    HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
    await HttpContext.Response.WriteAsJsonAsync(accepted, ct);
  }
}

public sealed class GetProjectReportJobStatusEndpoint(AppDbContext db, ReportGenerationJobService jobs)
  : Endpoint<GetProjectReportJobRequest, ReportGenerationJobStatus>
{
  private readonly AppDbContext _db = db;
  private readonly ReportGenerationJobService _jobs = jobs;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/reports/status/{jobId:guid}");
    Roles("user", "admin");
    Tags("Reports");
  }

  public override async Task HandleAsync(GetProjectReportJobRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var projectExists = await _db.ProjectItems.AsNoTracking()
      .AnyAsync(x => x.Id == req.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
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

    await Send.OkAsync(status, ct);
  }
}

public sealed class GetProjectReportJobResultEndpoint(AppDbContext db, ReportGenerationJobService jobs)
  : Endpoint<GetProjectReportJobRequest, ReportGenerationJobResult>
{
  private readonly AppDbContext _db = db;
  private readonly ReportGenerationJobService _jobs = jobs;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/reports/result/{jobId:guid}");
    Roles("user", "admin");
    Tags("Reports");
  }

  public override async Task HandleAsync(GetProjectReportJobRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return;
    }

    var projectExists = await _db.ProjectItems.AsNoTracking()
      .AnyAsync(x => x.Id == req.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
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

    if (result.Status is ReportJobStatuses.Pending or ReportJobStatuses.Running)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
      await HttpContext.Response.WriteAsJsonAsync(result, ct);
      return;
    }

    await Send.OkAsync(result, ct);
  }
}

public sealed class GetProjectReportRequest
{
  public Guid ProjectId { get; init; }
  public Guid ReportId { get; init; }
}

public sealed class GetProjectReportValidator : Validator<GetProjectReportRequest>
{
  public GetProjectReportValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.ReportId).NotEmpty();
  }
}

public sealed class GetProjectReportJobRequest
{
  public Guid ProjectId { get; init; }
  public Guid JobId { get; init; }
}

public sealed class GetProjectReportJobValidator : Validator<GetProjectReportJobRequest>
{
  public GetProjectReportJobValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.JobId).NotEmpty();
  }
}

public sealed class CreateProjectReportRequest
{
  public string? Topic { get; init; }
  public string? Instructions { get; init; }
  public string? Objective { get; init; }
  public string? ReportType { get; init; }
  public string? Level { get; init; }
  public IReadOnlyList<string>? Sections { get; init; }
  public string? Context { get; init; }
  public string? Tone { get; init; }
  public string? Depth { get; init; }
  public bool IncludeRecommendations { get; init; }
  public bool IncludeReferences { get; init; } = true;
  public int? MaxWords { get; init; }
  public bool StrictCompletion { get; init; } = true;
  public string? CitationMode { get; init; }
  public bool AvoidRepetition { get; init; } = true;
  public string? AiTier { get; init; }
  public string? SourcePolicy { get; init; }
  public IReadOnlyList<string>? PreferredDomains { get; init; }
  public IReadOnlyList<string>? RestrictedDomains { get; init; }
  public Guid? LibraryItemId { get; init; }
  public IReadOnlyList<string>? Urls { get; init; }
  public bool IncludeWeb { get; init; } = true;
}

public sealed class CreateProjectReportValidator : Validator<CreateProjectReportRequest>
{
  public CreateProjectReportValidator()
  {
    RuleFor(x => x.Topic).NotEmpty().MinimumLength(3).MaximumLength(200);
    RuleFor(x => x.Instructions).MaximumLength(4000);
    RuleFor(x => x.Objective).MaximumLength(500);
    RuleFor(x => x.ReportType).MaximumLength(64);
    RuleFor(x => x.Level).MaximumLength(64);
    RuleFor(x => x.Context).MaximumLength(2000);
    RuleFor(x => x.Tone).MaximumLength(64);
    RuleFor(x => x.Depth).MaximumLength(32);
    RuleFor(x => x.CitationMode).MaximumLength(32);
    RuleFor(x => x.AiTier).MaximumLength(64);
    RuleFor(x => x.SourcePolicy).MaximumLength(32);
    RuleFor(x => x.MaxWords).InclusiveBetween(300, 5000).When(x => x.MaxWords.HasValue);
    RuleFor(x => x.Sections).Must(sections => sections is null || sections.Count <= 12)
      .WithMessage("Maximum 12 sections allowed.");
    RuleFor(x => x.Urls).Must(urls => urls is null || urls.Count <= 3)
      .WithMessage("Maximum 3 URLs allowed.");
    RuleFor(x => x.PreferredDomains).Must(domains => domains is null || domains.Count <= 12)
      .WithMessage("Maximum 12 preferred domains allowed.");
    RuleFor(x => x.RestrictedDomains).Must(domains => domains is null || domains.Count <= 20)
      .WithMessage("Maximum 20 restricted domains allowed.");
  }
}

public sealed class EditProjectReportRequest
{
  public Guid ProjectId { get; init; }
  public Guid ReportId { get; init; }
  public string? Instruction { get; init; }
}

public sealed class EditProjectReportValidator : Validator<EditProjectReportRequest>
{
  public EditProjectReportValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
    RuleFor(x => x.ReportId).NotEmpty();
    RuleFor(x => x.Instruction).NotEmpty().MinimumLength(3).MaximumLength(2000);
  }
}
