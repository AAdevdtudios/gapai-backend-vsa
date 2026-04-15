namespace Core.Infrastructure.Logging;

public sealed record SystemAlert(
  Guid? UserId,
  string Service,
  string Endpoint,
  string ErrorCode,
  string Message,
  string TraceId,
  string RequestId,
  int StatusCode,
  object? Metadata,
  DateTimeOffset CreatedAtUtc);
