namespace Core.Shared.Contracts;

public static class HttpContextErrorExtensions
{
  public static Task WriteErrorAsync(
    this HttpContext context,
    string message,
    string? code = null,
    IDictionary<string, string[]>? errors = null,
    CancellationToken ct = default)
  {
    var statusCode = context.Response.StatusCode == 0
      ? StatusCodes.Status400BadRequest
      : context.Response.StatusCode;

    var resolvedCode = string.IsNullOrWhiteSpace(code)
      ? ApiErrorResponseFactory.MapCode(statusCode)
      : code;

    // Optional debug logging without buffering response bodies.
    try
    {
      var enabled = string.Equals(context.RequestServices.GetService<IConfiguration>()?["LOG_ERROR_RESPONSE_BODIES"], "true", StringComparison.OrdinalIgnoreCase);
      if (enabled && statusCode >= 400)
      {
        var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("ApiError");
        if (logger is not null)
        {
          var requestId = context.Response.Headers.TryGetValue("X-Request-Id", out var rid) ? rid.ToString() : context.TraceIdentifier;
          var traceId = context.TraceIdentifier;
          var safeMsg = (message ?? string.Empty);
          if (safeMsg.Length > 500) safeMsg = safeMsg[..500] + "...(truncated)";

          logger.LogWarning("API error | status={Status} | code={Code} | message={Message} | requestId={RequestId} | traceId={TraceId}",
            statusCode, resolvedCode, safeMsg, requestId, traceId);
        }
      }
    }
    catch
    {
      // ignore
    }

    return context.Response.WriteAsJsonAsync(
      new ApiErrorResponse(message ?? string.Empty, resolvedCode, ApiErrorResponseFactory.NormalizeErrors(errors)),
      ct);
  }
}
