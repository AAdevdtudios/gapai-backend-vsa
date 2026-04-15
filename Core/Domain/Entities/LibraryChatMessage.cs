namespace Core.Domain.Entities;

public enum ChatMessageRole
{
  User,
  Assistant
}

public sealed class LibraryChatMessage
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required Guid SessionId { get; set; }
  public required ChatMessageRole Role { get; set; }
  public required string Content { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

  // Navigation properties
  public LibraryChatSession? Session { get; set; }
}
