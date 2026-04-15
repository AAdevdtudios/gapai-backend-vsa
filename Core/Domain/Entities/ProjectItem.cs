using System;

namespace Core.Domain.Entities;

public enum ProjectIcons
{
  GraduationCap,
  FileText,
  Atom,
  Presentation,
  BookOpen,
  Folder,
  Target,
  Sparkles
}
public sealed class ProjectItem
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Title { get; set; }
  public string Description { get; set; } = string.Empty;
  public ProjectIcons Icon { get; set; } = ProjectIcons.GraduationCap;
  public string Color { get; set; } = "10b981"; // Tailwind's emerald-500
  public DateTimeOffset Start { get; set; }
  public DateTimeOffset? End { get; set; }
  public required Guid OwnerUserId { get; set; }
  public bool IsDeleted { get; set; }
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
