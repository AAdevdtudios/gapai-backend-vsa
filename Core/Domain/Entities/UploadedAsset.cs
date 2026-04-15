namespace Core.Domain.Entities;

public sealed class UploadedAsset
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public Guid? LibraryItemId { get; set; }
  public required string StorageKey { get; set; }
  public required string Url { get; set; }
  public required string FileName { get; set; }
  public required string ContentType { get; set; }
  public long SizeBytes { get; set; }
  public required string Purpose { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
