using Core.Infrastructure.Identity;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Authentication.Me;

public sealed class MeEndpoint(AuthService authService, SubscriptionService subscriptionService) : EndpointWithoutRequest
{
  private readonly AuthService _authService = authService;
  private readonly SubscriptionService _subscriptionService = subscriptionService;

  public override void Configure()
  {
    Get("/auth/me");
    Tags("Authentication");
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

    if (!_authService.TryGetUser(actor.UserId, out var user))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("User not found.", ct: ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    var subscription = await _subscriptionService.GetSummaryAsync(actor, ct);
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      user.Id,
      user.Email,
      user.Name,
      user.DisplayName,
      user.Role,
      user.CreatedAtUtc,
      user.IsLocked,
      user.IsDeleted,
      user.DeletedAtUtc,
      Subscription = subscription
    }, ct);
  }
}
