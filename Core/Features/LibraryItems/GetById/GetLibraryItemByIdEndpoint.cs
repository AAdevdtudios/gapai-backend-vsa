using System;
using Core.Infrastructure.Persistence.UsersLibrary;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.LibraryItems.GetById;

public sealed class GetLibraryItemByIdEndpoint(LibraryService libraryService) : Endpoint<GetLibraryItemByIdRequest>
{
  private readonly LibraryService _libraryService = libraryService;

  public override void Configure()
  {
    Get("/library/items/{libraryItemId:guid}");
    Roles("user", "admin");
    Tags("LibraryItems");
  }

  public override async Task HandleAsync(GetLibraryItemByIdRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var result = await _libraryService.GetById(actor, req.LibraryItemId);
    if (!result.Success)
    {
      await HttpContext.WriteLibraryItemFailureAsync(result, ct);
      return;
    }

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(LibraryItemsResponse.FromEntity(result.Data!), ct);
  }
}

public sealed class GetLibraryItemByIdRequest
{
  public required Guid LibraryItemId { get; init; }

}
