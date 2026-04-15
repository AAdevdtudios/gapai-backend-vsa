using System;

namespace Core.Domain.Entities;

public sealed class Category
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Name { get; set; }
  public required string Description { get; set; }
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
