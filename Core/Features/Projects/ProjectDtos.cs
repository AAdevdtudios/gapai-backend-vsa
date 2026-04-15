using Core.Domain.Entities;
using Core.Infrastructure.Persistence.Projects;

namespace Core.Features.Projects;

public sealed class ProjectResponse
{
  public required Guid Id { get; init; }
  public required string Title { get; init; }
  public required string Description { get; init; }
  public required ProjectIcons Icon { get; init; }
  public required string Color { get; init; }
  public required DateTimeOffset Start { get; init; }
  public DateTimeOffset? End { get; init; }
  public required Guid OwnerUserId { get; init; }
  public required int LibrariesCount { get; init; }
  public required int NotesCount { get; init; }
  public required IReadOnlyList<Guid> LibraryIds { get; init; }
  public required double ProgressScore { get; init; }
  public required int ProgressLevel { get; init; }
  public DateTimeOffset? ProgressCalculatedAtUtc { get; init; }
  public required DateTimeOffset UpdatedAtUtc { get; init; }
  public required DateTimeOffset CreatedAtUtc { get; init; }

  public static ProjectResponse FromModel(ProjectWithCounts model)
    => new()
    {
      Id = model.Project.Id,
      Title = model.Project.Title,
      Description = model.Project.Description,
      Icon = model.Project.Icon,
      Color = model.Project.Color,
      Start = model.Project.Start,
      End = model.Project.End,
      OwnerUserId = model.Project.OwnerUserId,
      LibrariesCount = model.LibrariesCount,
      NotesCount = model.NotesCount,
      LibraryIds = model.LibraryIds,
      ProgressScore = model.ProgressScore,
      ProgressLevel = model.ProgressLevel,
      ProgressCalculatedAtUtc = model.ProgressCalculatedAtUtc,
      UpdatedAtUtc = model.Project.UpdatedAtUtc,
      CreatedAtUtc = model.Project.CreatedAtUtc
    };
}

public static class ProjectHttpExtensions
{
  public static Task WriteProjectFailureAsync(this HttpContext context, ProjectFailure failure, string message, CancellationToken ct)
  {
    context.Response.StatusCode = failure switch
    {
      ProjectFailure.NotFound => StatusCodes.Status404NotFound,
      ProjectFailure.Forbidden => StatusCodes.Status403Forbidden,
      ProjectFailure.Conflict => StatusCodes.Status409Conflict,
      ProjectFailure.Validation => StatusCodes.Status400BadRequest,
      _ => StatusCodes.Status400BadRequest
    };

    // Optional debug logging without buffering.
    try
    {
      var enabled = string.Equals(context.RequestServices.GetService<IConfiguration>()?["LOG_ERROR_RESPONSE_BODIES"], "true", StringComparison.OrdinalIgnoreCase);
      if (enabled)
      {
        var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("ProjectError");
        if (logger is not null)
        {
          var requestId = context.Response.Headers.TryGetValue("X-Request-Id", out var rid) ? rid.ToString() : context.TraceIdentifier;
          logger.LogWarning("Project error | status={Status} | code={Code} | message={Message} | requestId={RequestId} | traceId={TraceId}",
            context.Response.StatusCode, failure.ToString(), message, requestId, context.TraceIdentifier);
        }
      }
    }
    catch
    {
      // ignore
    }

    return context.Response.WriteAsJsonAsync(new
    {
      error = message,
      code = failure.ToString()
    }, ct);
  }
}
