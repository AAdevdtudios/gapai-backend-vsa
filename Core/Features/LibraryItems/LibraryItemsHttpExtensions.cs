using System;
using Core.Domain.Entities;
using Core.Infrastructure.Persistence.UsersLibrary;

namespace Core.Features.LibraryItems;

public static class LibraryItemsHttpExtensions
{
  public static Task WriteLibraryItemFailureAsync<T>(this HttpContext context, LibraryResult<T> result, CancellationToken ct = default)
  {
    context.Response.StatusCode = result.Failure switch
    {
      LibraryFailure.NotFound => StatusCodes.Status404NotFound,
      LibraryFailure.Forbidden => StatusCodes.Status403Forbidden,
      LibraryFailure.Conflict => StatusCodes.Status409Conflict,
      LibraryFailure.Validation => StatusCodes.Status400BadRequest,
      _ => StatusCodes.Status400BadRequest
    };

    return context.Response.WriteAsJsonAsync(new
    {
      error = result.Message,
      code = result.Failure.ToString(),
      current = result.Data is LibraryItem item ? LibraryItemsResponse.FromEntity(item) : null
    }, ct);
  }
}
