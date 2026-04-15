using System.Diagnostics;
using System.Security.Claims;
using Core.Infrastructure.Admin;
using Microsoft.Extensions.Options;
using Core.Shared.Contracts;

namespace Core.Infrastructure.Logging;

public sealed class RequestLoggingMiddleware(
  RequestDelegate next,
  ILogger<RequestLoggingMiddleware> logger,
  ISystemAlertSink alertSink,
  IOptions<LoggingOptions> options)
{
  private readonly RequestDelegate _next = next;
  private readonly ILogger<RequestLoggingMiddleware> _logger = logger;
  private readonly ISystemAlertSink _alertSink = alertSink;
  private readonly LoggingOptions _options = options.Value;

  public async Task InvokeAsync(HttpContext context)
  {
    var requestId = context.Request.Headers.TryGetValue("X-Request-Id", out var incomingRequestId)
      ? incomingRequestId.ToString()
      : string.Empty;
    if (string.IsNullOrWhiteSpace(requestId))
    {
      requestId = context.TraceIdentifier;
    }

    context.Response.Headers["X-Request-Id"] = requestId;
    context.Response.Headers["X-Trace-Id"] = context.TraceIdentifier;

    var stopwatch = Stopwatch.StartNew();
    var method = context.Request.Method;
    var path = context.Request.Path.Value ?? "/";
    var query = context.Request.QueryString.HasValue ? context.Request.QueryString.Value : string.Empty;
    var traceId = context.TraceIdentifier;

    try
    {
      await _next(context);

      stopwatch.Stop();

      var statusCode = context.Response.StatusCode;
      var userId = GetUserId(context.User);
      var endpoint = context.GetEndpoint()?.DisplayName ?? "unknown";

      var level = statusCode >= 500
        ? LogLevel.Error
        : statusCode >= 400
          ? LogLevel.Warning
          : LogLevel.Information;

      _logger.Log(level,
        "HTTP {Method} {Path}{Query} responded {StatusCode} in {ElapsedMs}ms | userId={UserId} | endpoint={Endpoint} | requestId={RequestId} | traceId={TraceId}",
        method,
        path,
        query,
        statusCode,
        stopwatch.ElapsedMilliseconds,
        userId,
        endpoint,
        requestId,
        traceId);

      if (statusCode >= 500)
      {
        await WriteSystemErrorAsync(context, "Http" + statusCode, "Unhandled server error", traceId, statusCode, requestId);
      }
      else if (statusCode >= 400 && _options.LogClientErrors)
      {
        var tracked = _options.ClientErrorStatusCodes?.Contains(statusCode) == true;
        if (tracked)
        {
          await WriteSystemErrorAsync(context, "Http" + statusCode, "Client error", traceId, statusCode, requestId);
        }
      }
    }
    catch (Exception ex)
    {
      stopwatch.Stop();

      _logger.LogError(ex,
        "HTTP {Method} {Path}{Query} failed in {ElapsedMs}ms | userId={UserId} | requestId={RequestId} | traceId={TraceId}",
        method,
        path,
        query,
        stopwatch.ElapsedMilliseconds,
        GetUserId(context.User),
        requestId,
        traceId);

      await WriteSystemErrorAsync(context, ex.GetType().Name, ex.Message, traceId, 500, requestId);

      throw;
    }
  }

  private static string GetUserId(ClaimsPrincipal user)
  {
    if (user.Identity?.IsAuthenticated != true)
    {
      return "anonymous";
    }

    return user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "authenticated";
  }

  private async Task WriteSystemErrorAsync(HttpContext context, string errorCode, string message, string traceId, int statusCode, string requestId)
  {
    try
    {
      var actor = context.User.ToCurrentUser();
      await _alertSink.NotifyAsync(new SystemAlert(
        actor?.UserId,
        Service: "api",
        Endpoint: $"{context.Request.Method} {context.Request.Path}",
        ErrorCode: errorCode,
        Message: message,
        TraceId: traceId,
        RequestId: requestId,
        StatusCode: statusCode,
        Metadata: new
        {
          method = context.Request.Method,
          path = context.Request.Path.Value,
          query = context.Request.QueryString.Value,
          userAgent = context.Request.Headers.UserAgent.ToString(),
          ip = context.Connection.RemoteIpAddress?.ToString() ?? string.Empty
        },
        CreatedAtUtc: DateTimeOffset.UtcNow));
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "Failed persisting system error log.");
    }
  }
}
