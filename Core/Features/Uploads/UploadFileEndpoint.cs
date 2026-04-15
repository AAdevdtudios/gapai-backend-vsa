using Core.Infrastructure.Storage.UsersLibrary;
using Core.Infrastructure;
using Core.Infrastructure.Analytics;
using Core.Domain.Entities;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Uploads;

public sealed class UploadFileEndpoint(IUsersLibraryFileStorage fileStorage, AppDbContext db, ActivityLogService activityLogService) : Endpoint<UploadFileRequest>
{
  private readonly IUsersLibraryFileStorage _fileStorage = fileStorage;
  private readonly AppDbContext _db = db;
  private readonly ActivityLogService _activityLogService = activityLogService;

  public override void Configure()
  {
    Post("/uploads");
    Roles("user", "admin");
    AllowFileUploads();
    Tags("Uploads");
  }

  public override async Task HandleAsync(UploadFileRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var purpose = ParsePurpose(req.Purpose);
    if (purpose is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync("purpose must be 'note-image' or 'library-document'.", ct: ct);
      return;
    }

    try
    {
      if (req.LibraryItemId.HasValue)
      {
        var exists = await _db.LibraryItems.AsNoTracking()
          .AnyAsync(x => x.Id == req.LibraryItemId.Value && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
        if (!exists)
        {
          HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
          await HttpContext.WriteErrorAsync("Library item not found.", ct: ct);
          return;
        }
      }

      var stored = await _fileStorage.SaveUploadAsync(req.File, purpose.Value, ct);
      var asset = new UploadedAsset
      {
        OwnerUserId = actor.UserId,
        LibraryItemId = req.LibraryItemId,
        StorageKey = stored.Key,
        Url = stored.Url,
        FileName = stored.FileName,
        ContentType = stored.ContentType,
        SizeBytes = stored.Size,
        Purpose = ToPurposeLabel(stored.Purpose)
      };

      await _db.UploadedAssets.AddAsync(asset, ct);
      await _db.SaveChangesAsync(ct);

      var projectId = req.LibraryItemId.HasValue
        ? await _db.LibraryItems.AsNoTracking()
          .Where(x => x.Id == req.LibraryItemId.Value && x.OwnerUserId == actor.UserId)
          .Select(x => x.ProjectId)
          .FirstOrDefaultAsync(ct)
        : null;

      await _activityLogService.LogAsync(
        actor.UserId,
        "upload",
        purpose == UploadPurpose.LibraryDocument ? "Uploaded document" : "Uploaded note image",
        stored.FileName,
        projectId,
        req.LibraryItemId,
        ct: ct);

      HttpContext.Response.StatusCode = StatusCodes.Status201Created;
      await HttpContext.Response.WriteAsJsonAsync(new
      {
        asset.Id,
        stored.Key,
        stored.Url,
        stored.FileName,
        stored.ContentType,
        stored.Size,
        purpose = ToPurposeLabel(stored.Purpose)
      }, ct);
    }
    catch (Exception ex)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
      await HttpContext.WriteErrorAsync(ex.Message, ct: ct);
    }
  }

  private static UploadPurpose? ParsePurpose(string? value)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return UploadPurpose.NoteImage;
    }

    return value.Trim().ToLowerInvariant() switch
    {
      "note-image" => UploadPurpose.NoteImage,
      "library-document" => UploadPurpose.LibraryDocument,
      _ => null
    };
  }

  private static string ToPurposeLabel(UploadPurpose purpose)
    => purpose == UploadPurpose.NoteImage ? "note-image" : "library-document";
}

public sealed class UploadFileRequest
{
  public string? Purpose { get; init; }
  public Guid? LibraryItemId { get; init; }
  public required IFormFile File { get; init; }
}

public sealed class UploadFileValidator : Validator<UploadFileRequest>
{
  public UploadFileValidator()
  {
    RuleFor(x => x.File).NotNull();
    RuleFor(x => x.Purpose)
      .Must(x => string.IsNullOrWhiteSpace(x) || x is "note-image" or "library-document")
      .WithMessage("purpose must be 'note-image' or 'library-document'.");
  }
}
