namespace Core.Domain.Entities;

public sealed class LibraryChatSession
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid OwnerUserId { get; set; }
  public required Guid LibraryItemId { get; set; }
  public required string Title { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

  // Navigation properties
  public LibraryItem? LibraryItem { get; set; }
  public ICollection<LibraryChatMessage> Messages { get; set; } = new List<LibraryChatMessage>();
}
