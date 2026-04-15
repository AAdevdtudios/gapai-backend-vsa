using Core.Infrastructure.Adaptive;

namespace Core.Features.Ai;

public static class DirectAiRouteGuard
{
  public static bool IsDirectRouteBlocked(AdaptiveLearningOptions options) => options.SuspendDirectAiRoutes;
}
