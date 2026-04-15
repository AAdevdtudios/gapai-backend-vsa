using Core.Infrastructure.Persistence.Projects;

namespace Core.Features.Projects.Libraries;

public static class ProjectLibraryFilterParser
{
  public static ProjectLibraryFilter Parse(string? value, ProjectLibraryFilter fallback)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return fallback;
    }

    return value.Trim().ToLowerInvariant() switch
    {
      "all" => ProjectLibraryFilter.All,
      "notesonly" => ProjectLibraryFilter.NotesOnly,
      "notes_only" => ProjectLibraryFilter.NotesOnly,
      "notes-only" => ProjectLibraryFilter.NotesOnly,
      "excludenotes" => ProjectLibraryFilter.ExcludeNotes,
      "exclude_notes" => ProjectLibraryFilter.ExcludeNotes,
      "exclude-notes" => ProjectLibraryFilter.ExcludeNotes,
      _ => fallback
    };
  }
}
