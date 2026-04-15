using Core.Domain.Entities;
using Core.Infrastructure.Persistence.UsersLibrary;
using Core.Shared.Contracts;
using FastEndpoints;

namespace Core.Features.LibraryItems.List;

public sealed class ListLibraryItemsEndpoint(LibraryService libraryService) : EndpointWithoutRequest
{
  private readonly LibraryService _libraryService = libraryService;

  public override void Configure()
  {
    Get("/library/items");
    Roles("user", "admin");
    Tags("LibraryItems");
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

    var search = Query<string>("search", false);
    var typeString = Query<string>("type", false);
    var type = LibraryItemTypeParser.ParseType(typeString);
    var page = Query<int?>("page", false) ?? 1;
    var pageSize = Query<int?>("pageSize", false) ?? 20;

    var (items, totalCount, failure, message) = await _libraryService.ListItemsWithCount(actor, new LibraryListQuery(
      search,
      type,
      page,
      pageSize), ct);

    if (failure != LibraryFailure.None)
    {
      await HttpContext.WriteLibraryItemFailureAsync(new LibraryResult<IEnumerable<LibraryItem>>(false, failure, message ?? "Failed", null), ct);
      return;
    }

    var mappedItems = items.Select(LibraryItemsResponse.FromEntity).ToList();

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      count = totalCount,
      page,
      pageSize,
      items = mappedItems
    }, ct);
  }

}
