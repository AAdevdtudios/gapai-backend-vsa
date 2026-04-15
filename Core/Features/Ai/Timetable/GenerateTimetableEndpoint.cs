using Core.Infrastructure.Persistence.Ai;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Ai.Timetable;

public sealed class GenerateTimetableEndpoint(TimetableGenerationService timetableService)
  : Endpoint<GenerateTimetableRequest, TimetableResponse>
{
  private readonly TimetableGenerationService _timetableService = timetableService;

  public override void Configure()
  {
    Post("/api/ai/timetable");
    Roles("user", "admin");
    Tags("Ai");
  }

  public override async Task HandleAsync(GenerateTimetableRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await SendErrorAsync(StatusCodes.Status401Unauthorized, "Unauthorized", ct);
      return;
    }

    var result = await _timetableService.GenerateTimetableAsync(actor, req, ct);

    if (result is null)
    {
      await SendErrorAsync(StatusCodes.Status400BadRequest, "Failed to generate timetable", ct);
      return;
    }

    await Send.OkAsync(result, cancellation: ct);
  }

  private Task SendErrorAsync(int statusCode, string message, CancellationToken ct)
  {
    HttpContext.Response.StatusCode = statusCode;
    return HttpContext.WriteErrorAsync(message, ct: ct);
  }
}

public sealed class GenerateTimetableValidator : Validator<GenerateTimetableRequest>
{
  public GenerateTimetableValidator()
  {
    RuleFor(x => x.Subjects).NotEmpty().Must(s => s.Any()).WithMessage("At least one subject is required");
    RuleFor(x => x.StudyHoursPerDay).InclusiveBetween(1, 12);
    RuleFor(x => x.BreakMinutes).InclusiveBetween(5, 120);
    RuleFor(x => x.StudyStyle)
      .NotEmpty()
      .Must(x => StudyStyles.Allowed.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("studyStyle must be distributed, cram, or balanced.");
  }
}
