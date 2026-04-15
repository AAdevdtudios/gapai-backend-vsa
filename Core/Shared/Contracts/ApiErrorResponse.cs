using System.Text.Json.Serialization;
using FluentValidation.Results;

namespace Core.Shared.Contracts;

public sealed record ApiErrorResponse(
  string Error,
  string Code,
  [property: JsonPropertyName("errors")] IReadOnlyDictionary<string, string[]> Errors);

public static class ApiErrorResponseFactory
{
  public static readonly IReadOnlyDictionary<string, string[]> EmptyErrors =
    new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

  public static ApiErrorResponse FromStatus(int statusCode, string message, IDictionary<string, string[]>? errors = null)
    => new(message, MapCode(statusCode), NormalizeErrors(errors));

  public static ApiErrorResponse FromFailures(IReadOnlyCollection<ValidationFailure> failures, int statusCode)
  {
    var errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    foreach (var failure in failures)
    {
      var key = NormalizeFieldName(failure.PropertyName);
      if (!errors.TryGetValue(key, out var list))
      {
        list = new List<string>();
        errors[key] = list;
      }

      if (!string.IsNullOrWhiteSpace(failure.ErrorMessage) && !list.Contains(failure.ErrorMessage))
      {
        list.Add(failure.ErrorMessage);
      }
    }

    var normalized = errors.ToDictionary(k => k.Key, v => v.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    return new ApiErrorResponse("Validation failed.", MapCode(statusCode), NormalizeErrors(normalized));
  }

  public static IReadOnlyDictionary<string, string[]> NormalizeErrors(IDictionary<string, string[]>? errors)
  {
    if (errors is null || errors.Count == 0)
    {
      return EmptyErrors;
    }

    return new Dictionary<string, string[]>(errors, StringComparer.OrdinalIgnoreCase);
  }

  private static string NormalizeFieldName(string? propertyName)
  {
    if (string.IsNullOrWhiteSpace(propertyName))
    {
      return "general";
    }

    var trimmed = propertyName.Trim();
    if (trimmed.Length == 1)
    {
      return trimmed.ToLowerInvariant();
    }

    return char.ToLowerInvariant(trimmed[0]) + trimmed[1..];
  }

  public static string MapCode(int statusCode) => statusCode switch
  {
    StatusCodes.Status400BadRequest => "Validation",
    StatusCodes.Status401Unauthorized => "Unauthorized",
    StatusCodes.Status403Forbidden => "Forbidden",
    StatusCodes.Status404NotFound => "NotFound",
    StatusCodes.Status405MethodNotAllowed => "MethodNotAllowed",
    StatusCodes.Status409Conflict => "Conflict",
    StatusCodes.Status410Gone => "Gone",
    StatusCodes.Status415UnsupportedMediaType => "UnsupportedMediaType",
    StatusCodes.Status423Locked => "Locked",
    StatusCodes.Status429TooManyRequests => "RateLimited",
    StatusCodes.Status500InternalServerError => "ServerError",
    _ => "HttpError"
  };
}
