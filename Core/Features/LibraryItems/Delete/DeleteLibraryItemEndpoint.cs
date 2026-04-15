using System;
using Core.Infrastructure.Persistence.UsersLibrary;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.LibraryItems.Delete;

public sealed class DeleteLibraryItemEndpoint(LibraryService libraryService) : Endpoint<DeleteLibraryItemRequest>
{
  private readonly LibraryService _libraryService = libraryService;
  public override void Configure()
  {
    Delete("/library/items/{libraryItemId:guid}");
    Roles("user", "admin");
    Tags("LibraryItems");
  }
  public override async Task HandleAsync(DeleteLibraryItemRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }
    var result = await _libraryService.Delete(actor, req.LibraryItemId, ct);
    if (!result.Success)
    {
      await HttpContext.WriteLibraryItemFailureAsync(result, ct);
      return;
    }
    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      message = result.Message,
      deletedLibraryItemId = result.Data!.Id,
      affectedProjectId = result.Data.ProjectId
    }, ct);
  }
}

public sealed class DeleteLibraryItemRequest
{
  public required Guid LibraryItemId { get; init; }
}
