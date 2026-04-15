namespace Core.Domain.Entities;

public sealed class LibraryChunk
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid LibraryItemId { get; set; }
  public required Guid OwnerUserId { get; set; }
  public required string Text { get; set; }
  public int CharCount { get; set; }
  public int TokenCount { get; set; }
  public float[]? Embedding { get; set; } // Vector embedding for similarity search
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

  // Navigation properties
  public LibraryItem? LibraryItem { get; set; }
}
