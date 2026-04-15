using Core.Infrastructure.Analytics;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Analytics;

public sealed class GetAnalyticsEndpoint(AnalyticsService analyticsService) : EndpointWithoutRequest
{
  private readonly AnalyticsService _analyticsService = analyticsService;

  public override void Configure()
  {
    Get("/analytics");
    Roles("user", "admin");
    Tags("Analytics");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _analyticsService.GetSummaryAsync(actor, ct);
    await Send.OkAsync(result, ct);
  }
}

public sealed class GetProjectAnalyticsEndpoint(AnalyticsService analyticsService) : Endpoint<GetProjectAnalyticsRequest>
{
  private readonly AnalyticsService _analyticsService = analyticsService;

  public override void Configure()
  {
    Get("/projects/{projectId:guid}/analytics");
    Roles("user", "admin");
    Tags("Analytics");
  }

  public override async Task HandleAsync(GetProjectAnalyticsRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _analyticsService.GetProjectSummaryAsync(actor, req.ProjectId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class GetProjectAnalyticsRequest
{
  public Guid ProjectId { get; init; }
}
