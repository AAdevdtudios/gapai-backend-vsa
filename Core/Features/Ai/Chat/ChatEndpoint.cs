using Core.Infrastructure.Adaptive;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.Ai.Chat;

public sealed class ChatEndpoint(
  AiChatService chatService,
  AdaptiveLearningOptions adaptiveOptions,
  SubscriptionService subscriptionService,
  AiOptions aiOptions) : Endpoint<ChatRequest, ChatResponse>
{
  private readonly AiChatService _chatService = chatService;
  private readonly AdaptiveLearningOptions _adaptiveOptions = adaptiveOptions;
  private readonly SubscriptionService _subscriptionService = subscriptionService;
  private readonly AiOptions _aiOptions = aiOptions;

  public override void Configure()
  {
    Post("/api/ai/chat");
    Roles("user", "admin");
    Tags("Ai");
  }

  public override async Task HandleAsync(ChatRequest req, CancellationToken ct)
  {
    if (Core.Features.Ai.DirectAiRouteGuard.IsDirectRouteBlocked(_adaptiveOptions))
    {
      await SendErrorAsync(StatusCodes.Status410Gone, "Direct AI chat endpoint is temporarily suspended.", ct);
      return;
    }

    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      await SendErrorAsync(StatusCodes.Status401Unauthorized, "Unauthorized", ct);
      return;
    }

    var requestedTier = string.IsNullOrWhiteSpace(req.AiTier) ? _aiOptions.ChatAccessTier : req.AiTier.Trim();
    var access = await _subscriptionService.CheckChatAccessAsync(actor, requestedTier, ct);
    if (!access.Allowed)
    {
      await SendErrorAsync(StatusCodes.Status403Forbidden, access.Error ?? "Chat access forbidden.", ct);
      return;
    }

    var attempt = await _chatService.TryChatAsync(actor, req, ct);
    if (!attempt.Success || attempt.Data is null)
    {
      await SendErrorAsync(StatusCodes.Status400BadRequest, attempt.Message, ct);
      return;
    }

    await Send.OkAsync(attempt.Data, cancellation: ct);
  }

  private Task SendErrorAsync(int statusCode, string message, CancellationToken ct)
  {
    HttpContext.Response.StatusCode = statusCode;
    return HttpContext.WriteErrorAsync(message, ct: ct);
  }
}

public sealed class ChatRequestValidator : Validator<ChatRequest>
{
  public ChatRequestValidator()
  {
    RuleFor(x => x.LibraryItemId).NotEmpty();
    RuleFor(x => x.Message).NotEmpty().MinimumLength(1).MaximumLength(4000);
    When(x => !string.IsNullOrWhiteSpace(x.AiTier), () =>
    {
      RuleFor(x => x.AiTier!).MaximumLength(64);
    });
  }
}
