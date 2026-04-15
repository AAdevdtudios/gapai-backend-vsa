using Core.Infrastructure.Storage.UsersLibrary;
using Core.Infrastructure;
using Core.Infrastructure.Analytics;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Uploads;

public sealed class DeleteUploadEndpoint(IUsersLibraryFileStorage fileStorage, AppDbContext db, ActivityLogService activityLogService) : Endpoint<DeleteUploadRequest>
{
  private readonly IUsersLibraryFileStorage _fileStorage = fileStorage;
  private readonly AppDbContext _db = db;
  private readonly ActivityLogService _activityLogService = activityLogService;

  public override void Configure()
  {
    Delete("/uploads");
    Roles("user", "admin");
    Tags("Uploads");
  }

  public override async Task HandleAsync(DeleteUploadRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var target = !string.IsNullOrWhiteSpace(req.Key) ? req.Key : req.Url;
    if (string.IsNullOrWhiteSpace(target))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync("Provide key or url.", ct: ct);
      return;
    }

    var asset = await _db.UploadedAssets
      .SingleOrDefaultAsync(x =>
        x.OwnerUserId == actor.UserId &&
        ((!string.IsNullOrWhiteSpace(req.Key) && x.StorageKey == req.Key) ||
         (!string.IsNullOrWhiteSpace(req.Url) && x.Url == req.Url)), ct);

    if (asset is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Upload not found.", ct: ct);
      return;
    }

    try
    {
      await _fileStorage.DeleteUploadAsync(asset.StorageKey, ct);
      _db.UploadedAssets.Remove(asset);
      await _db.SaveChangesAsync(ct);

      Guid? projectId = null;
      if (asset.LibraryItemId.HasValue)
      {
        projectId = await _db.LibraryItems.AsNoTracking()
          .Where(x => x.Id == asset.LibraryItemId.Value && x.OwnerUserId == actor.UserId)
          .Select(x => x.ProjectId)
          .FirstOrDefaultAsync(ct);
      }

      await _activityLogService.LogAsync(
        actor.UserId,
        "upload-deleted",
        "Deleted upload",
        asset.FileName,
        projectId,
        asset.LibraryItemId,
        ct: ct);

      await HttpContext.Response.WriteAsJsonAsync(new { message = "Upload deleted permanently." }, ct);
    }
    catch (Exception ex)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(ex.Message, ct: ct);
    }
  }

}

public sealed class DeleteUploadRequest
{
  public string? Key { get; init; }
  public string? Url { get; init; }
}

public sealed class DeleteUploadValidator : Validator<DeleteUploadRequest>
{
  public DeleteUploadValidator()
  {
    RuleFor(x => x)
      .Must(x => !string.IsNullOrWhiteSpace(x.Key) || !string.IsNullOrWhiteSpace(x.Url))
      .WithMessage("Provide key or url.");
  }
}
