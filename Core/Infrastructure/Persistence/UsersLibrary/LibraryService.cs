using Core.Domain.Entities;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Subscriptions;
using Core.Infrastructure.Storage.UsersLibrary;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using System.IO;
using System.Text.RegularExpressions;

namespace Core.Infrastructure.Persistence.UsersLibrary;

public sealed class LibraryService(
  AppDbContext db,
  IUsersLibraryFileStorage fileStorage,
  PdfTextExtractionService pdfTextExtractionService,
  SubscriptionService subscriptionService,
  AiOptions aiOptions,
  ActivityLogService activityLogService)
{
  private readonly AppDbContext _db = db;
  private readonly IUsersLibraryFileStorage _fileStorage = fileStorage;
  private readonly PdfTextExtractionService _pdfTextExtractionService = pdfTextExtractionService;
  private readonly SubscriptionService _subscriptionService = subscriptionService;
  private readonly AiOptions _aiOptions = aiOptions;
  private readonly ActivityLogService _activityLogService = activityLogService;

  public async Task<LibraryResult<LibraryItem>> Create(CurrentUser actor, CreateLibraryModel createLibraryModel, CancellationToken ct = default)
  {
    try
    {
      if (createLibraryModel.Type == LibraryItemType.Url && !LibraryUrlPolicy.IsAllowedLibraryUrl(createLibraryModel.Url))
      {
        return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Url must be a valid http/https URL for a normal website or PDF.");
      }

      if (createLibraryModel.Type == LibraryItemType.Docs)
      {
        if (createLibraryModel.File is not null && !string.IsNullOrWhiteSpace(createLibraryModel.DocsUrl))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Provide either file or docsUrl, not both.");
        }

        if (createLibraryModel.File is null && string.IsNullOrWhiteSpace(createLibraryModel.DocsUrl))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "File or docsUrl is required for Docs type.");
        }

        if (createLibraryModel.File is not null && createLibraryModel.File.Length > _aiOptions.MaxFileSizeBytes)
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, $"File exceeds max size {_aiOptions.MaxFileSizeBytes} bytes.");
        }

        if (!string.IsNullOrWhiteSpace(createLibraryModel.DocsUrl) &&
            !LibraryUrlPolicy.IsAllowedDocsUrl(createLibraryModel.DocsUrl))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "docsUrl must be a valid http/https PDF URL.");
        }

        if (createLibraryModel.File is not null)
        {
          var ext = Path.GetExtension(createLibraryModel.File.FileName);
          if (!string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
          {
            return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Only PDF files are supported for documents.");
          }
        }
      }

      var now = DateTimeOffset.UtcNow;

      var item = new LibraryItem
      {
        OwnerUserId = actor.UserId,
        Title = createLibraryModel.Title.Trim(),
        Content = createLibraryModel.Content?.Trim() ?? string.Empty,
        Url = createLibraryModel.Url?.Trim() ?? string.Empty,
        LibraryItemType = createLibraryModel.Type,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
        IsDeleted = false
      };

      if (createLibraryModel.Type == LibraryItemType.Docs)
      {
        item.DocsUrl = createLibraryModel.File is not null
          ? await _fileStorage.SaveDocsFileAsync(createLibraryModel.File, ct)
          : createLibraryModel.DocsUrl!.Trim();

        var pageCount = await _pdfTextExtractionService.GetPageCountAsync(item.DocsUrl, _aiOptions.MaxFileSizeBytes, ct);
        var quota = await _subscriptionService.CheckDocumentQuotaAsync(actor, 1, pageCount, null, ct);
        if (!quota.Allowed)
        {
          if (createLibraryModel.File is not null)
          {
            await _fileStorage.DeleteDocsFileAsync(item.DocsUrl, ct);
          }

          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Forbidden, quota.Error ?? "Document quota exceeded.");
        }
      }

      await _db.LibraryItems.AddAsync(item, ct);
      await _db.SaveChangesAsync(ct);

      await SyncUploadedAssetsAsync(item, actor, ct);
      await _activityLogService.LogAsync(
        actor.UserId,
        "library-created",
        item.LibraryItemType switch
        {
          LibraryItemType.Docs => "Created document",
          LibraryItemType.Url => "Created link",
          _ => "Created note"
        },
        item.Title,
        item.ProjectId,
        item.Id,
        ct: ct);

      var refreshed = await _db.LibraryItems.AsNoTracking().SingleAsync(x => x.Id == item.Id, ct);
      return LibraryResult<LibraryItem>.Ok(refreshed);
    }
    catch (Exception ex)
    {
      return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, $"Failed to create library item: {ex.Message}");
    }
  }

  public async Task<(IEnumerable<LibraryItem> Items, int TotalCount, LibraryFailure Failure, string? Message)> ListItemsWithCount(CurrentUser actor, LibraryListQuery queryModel, CancellationToken ct = default)
  {
    var page = Math.Max(1, queryModel.Page);
    var pageSize = Math.Clamp(queryModel.PageSize, 1, 100);

    try
    {
      var query = _db.LibraryItems
        .AsNoTracking()
        .Where(x => x.OwnerUserId == actor.UserId && !x.IsDeleted);

      if (!string.IsNullOrWhiteSpace(queryModel.Search))
      {
        var term = $"%{queryModel.Search.Trim()}%";
        query = query.Where(x => EF.Functions.ILike(x.Title, term) || EF.Functions.ILike(x.Content, term) || EF.Functions.ILike(x.Url, term));
      }

      if (queryModel.Type.HasValue)
      {
        query = query.Where(x => x.LibraryItemType == queryModel.Type.Value);
      }

      var totalCount = await query.CountAsync(ct);
      var items = await query
        .OrderByDescending(x => x.UpdatedAtUtc)
        .Skip((page - 1) * pageSize)
        .Take(pageSize)
        .ToListAsync(ct);

      return (items, totalCount, LibraryFailure.None, null);
    }
    catch (Exception ex)
    {
      return (Enumerable.Empty<LibraryItem>(), 0, LibraryFailure.Validation, $"Failed to list library items: {ex.Message}");
    }
  }

  public async Task<LibraryResult<LibraryItem>> Update(CurrentUser actor, UpdateLibraryModel updateModel, CancellationToken ct = default)
  {
    try
    {
      var item = await _db.LibraryItems
        .SingleOrDefaultAsync(x => x.Id == updateModel.LibraryId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (item is null)
      {
        return LibraryResult<LibraryItem>.Fail(LibraryFailure.NotFound, "Library item not found.");
      }

      var changed = false;

      if (updateModel.Title is not null)
      {
        var title = updateModel.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Title cannot be empty.");
        }

        item.Title = title;
        changed = true;
      }

      if (updateModel.Content is not null)
      {
        item.Content = updateModel.Content.Trim();
        changed = true;
      }

      if (updateModel.Url is not null)
      {
        if (!LibraryUrlPolicy.IsAllowedLibraryUrl(updateModel.Url))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Url must be a valid http/https URL for a normal website or PDF.");
        }

        item.Url = updateModel.Url.Trim();
        changed = true;
      }

      if (updateModel.File is not null && !string.IsNullOrWhiteSpace(updateModel.DocsUrl))
      {
        return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Provide either file or docsUrl, not both.");
      }

      var targetType = updateModel.Type ?? item.LibraryItemType;

      if (updateModel.Type.HasValue)
      {
        item.LibraryItemType = updateModel.Type.Value;
        changed = true;
      }

      if (updateModel.File is not null)
      {
        if (targetType != LibraryItemType.Docs)
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "File upload is only allowed for Docs type.");
        }

        var ext = Path.GetExtension(updateModel.File.FileName);
        if (!string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Only PDF files are supported for documents.");
        }

        if (updateModel.File.Length > _aiOptions.MaxFileSizeBytes)
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, $"File exceeds max size {_aiOptions.MaxFileSizeBytes} bytes.");
        }

        var previousDocsUrl = item.DocsUrl;
        var newDocsUrl = await _fileStorage.SaveDocsFileAsync(updateModel.File, ct);
        var pageCount = await _pdfTextExtractionService.GetPageCountAsync(newDocsUrl, _aiOptions.MaxFileSizeBytes, ct);
        var additionalDocs = item.LibraryItemType == LibraryItemType.Docs ? 0 : 1;
        var quota = await _subscriptionService.CheckDocumentQuotaAsync(actor, additionalDocs, pageCount, item.Id, ct);
        if (!quota.Allowed)
        {
          await _fileStorage.DeleteDocsFileAsync(newDocsUrl, ct);
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Forbidden, quota.Error ?? "Document quota exceeded.");
        }

        if (!string.IsNullOrWhiteSpace(previousDocsUrl))
        {
          await _fileStorage.DeleteDocsFileAsync(previousDocsUrl, ct);
        }

        item.DocsUrl = newDocsUrl;
        changed = true;
      }
      else if (updateModel.DocsUrl is not null)
      {
        if (targetType != LibraryItemType.Docs)
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "docsUrl is only allowed for Docs type.");
        }

        var docsUrl = updateModel.DocsUrl.Trim();
        if (string.IsNullOrWhiteSpace(docsUrl))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "docsUrl cannot be empty.");
        }

        if (!LibraryUrlPolicy.IsAllowedDocsUrl(docsUrl))
        {
          return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "docsUrl must be a valid http/https PDF URL.");
        }

        if (!string.Equals(item.DocsUrl, docsUrl, StringComparison.Ordinal))
        {
          var pageCount = await _pdfTextExtractionService.GetPageCountAsync(docsUrl, _aiOptions.MaxFileSizeBytes, ct);
          var additionalDocs = item.LibraryItemType == LibraryItemType.Docs ? 0 : 1;
          var quota = await _subscriptionService.CheckDocumentQuotaAsync(actor, additionalDocs, pageCount, item.Id, ct);
          if (!quota.Allowed)
          {
            return LibraryResult<LibraryItem>.Fail(LibraryFailure.Forbidden, quota.Error ?? "Document quota exceeded.");
          }

          item.DocsUrl = docsUrl;
          changed = true;
        }
      }
      else if (updateModel.Type == LibraryItemType.Docs && string.IsNullOrWhiteSpace(item.DocsUrl))
      {
        return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "Docs type requires a file or docsUrl when no docs file exists yet.");
      }

      if (!changed)
      {
        return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, "No valid fields supplied for update.");
      }

      item.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _db.SaveChangesAsync(ct);

      await SyncUploadedAssetsAsync(item, actor, ct);
      await _activityLogService.LogAsync(
        actor.UserId,
        "library-updated",
        item.LibraryItemType switch
        {
          LibraryItemType.Docs => "Updated document",
          LibraryItemType.Url => "Updated link",
          _ => "Updated note"
        },
        item.Title,
        item.ProjectId,
        item.Id,
        ct: ct);

      var refreshed = await _db.LibraryItems.AsNoTracking().SingleAsync(x => x.Id == item.Id, ct);
      return LibraryResult<LibraryItem>.Ok(refreshed);
    }
    catch (Exception ex)
    {
      return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, $"Failed to update library item: {ex.Message}");
    }
  }

  public async Task<LibraryResult<LibraryItem>> GetById(CurrentUser actor, Guid libraryId, CancellationToken ct = default)
  {
    try
    {
      var item = await _db.LibraryItems
        .AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == libraryId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      return item is null
        ? LibraryResult<LibraryItem>.Fail(LibraryFailure.NotFound, "Library item not found.")
        : LibraryResult<LibraryItem>.Ok(item);
    }
    catch (Exception ex)
    {
      return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, $"Failed to get library item: {ex.Message}");
    }
  }

  public async Task<LibraryResult<LibraryItem>> Delete(CurrentUser actor, Guid libraryId, CancellationToken ct = default)
  {
    try
    {
      var item = await _db.LibraryItems
        .SingleOrDefaultAsync(x => x.Id == libraryId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (item is null)
      {
        return LibraryResult<LibraryItem>.Fail(LibraryFailure.NotFound, "Library item not found.");
      }

      var affectedProjectId = item.ProjectId;

      var deletedCopy = new LibraryItem
      {
        Id = item.Id,
        Title = item.Title,
        DocsUrl = item.DocsUrl,
        Url = item.Url,
        Content = item.Content,
        OwnerUserId = item.OwnerUserId,
        ProjectId = item.ProjectId,
        IsDeleted = false,
        LibraryItemType = item.LibraryItemType,
        AiSummary = item.AiSummary,
        AiInsightVersion = item.AiInsightVersion,
        AiLastAnalyzedAtUtc = item.AiLastAnalyzedAtUtc,
        ProcessedPageCount = item.ProcessedPageCount,
        ContentProcessedAtUtc = item.ContentProcessedAtUtc,
        UpdatedAtUtc = item.UpdatedAtUtc,
        CreatedAtUtc = item.CreatedAtUtc
      };

      var linkedAssets = await _db.UploadedAssets
        .Where(x => x.OwnerUserId == actor.UserId && x.LibraryItemId == libraryId)
        .ToListAsync(ct);

      foreach (var asset in linkedAssets)
      {
        await _fileStorage.DeleteUploadAsync(asset.StorageKey, ct);
      }

      _db.UploadedAssets.RemoveRange(linkedAssets);

      _db.LibraryItems.Remove(item);

      if (affectedProjectId.HasValue)
      {
        await _db.ProjectItems
          .Where(x => x.Id == affectedProjectId.Value && x.OwnerUserId == actor.UserId && !x.IsDeleted)
          .ExecuteUpdateAsync(x => x.SetProperty(p => p.UpdatedAtUtc, DateTimeOffset.UtcNow), ct);
      }

      await _db.SaveChangesAsync(ct);

      await _activityLogService.LogAsync(
        actor.UserId,
        "library-deleted",
        deletedCopy.LibraryItemType switch
        {
          LibraryItemType.Docs => "Deleted document",
          LibraryItemType.Url => "Deleted link",
          _ => "Deleted note"
        },
        deletedCopy.Title,
        deletedCopy.ProjectId,
        null,
        ct: ct);

      return LibraryResult<LibraryItem>.Ok(deletedCopy, "Library item permanently deleted.");
    }
    catch (Exception ex)
    {
      return LibraryResult<LibraryItem>.Fail(LibraryFailure.Validation, $"Failed to delete library item: {ex.Message}");
    }
  }

  private async Task SyncUploadedAssetsAsync(LibraryItem item, CurrentUser actor, CancellationToken ct)
  {
    await SyncDocumentAssetAsync(item, actor, ct);
    await SyncNoteImageAssetsAsync(item, actor, ct);
  }

  private async Task SyncDocumentAssetAsync(LibraryItem item, CurrentUser actor, CancellationToken ct)
  {
    var linkedDocAssets = await _db.UploadedAssets
      .Where(x => x.OwnerUserId == actor.UserId && x.LibraryItemId == item.Id && x.Purpose == "library-document")
      .ToListAsync(ct);

    if (item.LibraryItemType != LibraryItemType.Docs || string.IsNullOrWhiteSpace(item.DocsUrl))
    {
      foreach (var asset in linkedDocAssets)
      {
        await _fileStorage.DeleteUploadAsync(asset.StorageKey, ct);
      }

      if (linkedDocAssets.Count > 0)
      {
        _db.UploadedAssets.RemoveRange(linkedDocAssets);
        await _db.SaveChangesAsync(ct);
      }

      return;
    }

    var currentDocAsset = await _db.UploadedAssets
      .SingleOrDefaultAsync(x => x.OwnerUserId == actor.UserId && x.Url == item.DocsUrl && x.Purpose == "library-document", ct);

    foreach (var asset in linkedDocAssets.Where(x => x.Url != item.DocsUrl))
    {
      await _fileStorage.DeleteUploadAsync(asset.StorageKey, ct);
      _db.UploadedAssets.Remove(asset);
    }

    if (currentDocAsset is not null && currentDocAsset.LibraryItemId != item.Id)
    {
      currentDocAsset.LibraryItemId = item.Id;
    }

    await _db.SaveChangesAsync(ct);
  }

  private async Task SyncNoteImageAssetsAsync(LibraryItem item, CurrentUser actor, CancellationToken ct)
  {
    var linkedNoteAssets = await _db.UploadedAssets
      .Where(x => x.OwnerUserId == actor.UserId && x.LibraryItemId == item.Id && x.Purpose == "note-image")
      .ToListAsync(ct);

    if (item.LibraryItemType != LibraryItemType.Note || string.IsNullOrWhiteSpace(item.Content))
    {
      foreach (var asset in linkedNoteAssets)
      {
        await _fileStorage.DeleteUploadAsync(asset.StorageKey, ct);
      }

      if (linkedNoteAssets.Count > 0)
      {
        _db.UploadedAssets.RemoveRange(linkedNoteAssets);
        await _db.SaveChangesAsync(ct);
      }

      return;
    }

    var referencedUrls = ExtractReferencedUploadUrls(item.Content);
    var referencedAssets = await _db.UploadedAssets
      .Where(x => x.OwnerUserId == actor.UserId && x.Purpose == "note-image" && referencedUrls.Contains(x.Url))
      .ToListAsync(ct);

    foreach (var asset in linkedNoteAssets.Where(x => !referencedUrls.Contains(x.Url)))
    {
      await _fileStorage.DeleteUploadAsync(asset.StorageKey, ct);
      _db.UploadedAssets.Remove(asset);
    }

    foreach (var asset in referencedAssets)
    {
      if (asset.LibraryItemId is null || asset.LibraryItemId == item.Id)
      {
        asset.LibraryItemId = item.Id;
      }
    }

    await _db.SaveChangesAsync(ct);
  }

  private static HashSet<string> ExtractReferencedUploadUrls(string content)
  {
    var urls = Regex.Matches(content, @"https?://[^\s""')>]+", RegexOptions.IgnoreCase)
      .Select(x => x.Value.Trim())
      .Where(x => x.Contains("/uploads/", StringComparison.OrdinalIgnoreCase))
      .ToHashSet(StringComparer.OrdinalIgnoreCase);

    return urls;
  }
}
