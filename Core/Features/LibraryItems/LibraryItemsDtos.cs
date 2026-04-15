using Core.Domain.Entities;

namespace Core.Features.LibraryItems;

public sealed class LibraryItemsResponse
{
  public required Guid Id { get; init; }
  public required string Title { get; init; }
  public string DocsUrl { get; init; } = string.Empty;
  public string Url { get; init; } = string.Empty;
  public string Content { get; init; } = string.Empty;
  public string IngestionStatus { get; init; } = LibraryIngestionStatus.Pending;
  public string IngestionError { get; init; } = string.Empty;
  public int ProcessedPageCount { get; init; }
  public DateTimeOffset? ContentProcessedAtUtc { get; init; }
  public required Guid OwnerUserId { get; init; }
  public bool IsDeleted { get; init; }
  public LibraryItemType LibraryItemType { get; init; } = LibraryItemType.Note;
  public DateTimeOffset UpdatedAtUtc { get; init; }
  public DateTimeOffset CreatedAtUtc { get; init; }

  public static LibraryItemsResponse FromEntity(LibraryItem item)
    => new()
    {
      Id = item.Id,
      Title = item.Title,
      DocsUrl = item.DocsUrl,
      Url = item.Url,
      Content = item.Content,
      IngestionStatus = item.IngestionStatus,
      IngestionError = item.IngestionError,
      ProcessedPageCount = item.ProcessedPageCount,
      ContentProcessedAtUtc = item.ContentProcessedAtUtc,
      OwnerUserId = item.OwnerUserId,
      IsDeleted = item.IsDeleted,
      LibraryItemType = item.LibraryItemType,
      UpdatedAtUtc = item.UpdatedAtUtc,
      CreatedAtUtc = item.CreatedAtUtc
    };
}
