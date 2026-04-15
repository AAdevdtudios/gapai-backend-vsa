using Core.Domain.Entities;
using Core.Domain.Entities.Adaptive;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Persistence.Adaptive;
using Core.Infrastructure.Persistence.Ai;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Projects;

public sealed class ProjectService(
  AppDbContext db,
  ActivityLogService activityLogService,
  LibraryContentIngestionService ingestionService,
  LibraryInsightService insightService)
{
  private const int MaxLibrariesPerProject = 10;

  private readonly AppDbContext _db = db;
  private readonly ActivityLogService _activityLogService = activityLogService;
  private readonly LibraryContentIngestionService _ingestionService = ingestionService;
  private readonly LibraryInsightService _insightService = insightService;

  public async Task<ProjectResult<ProjectWithCounts>> Create(CurrentUser actor, CreateProjectModel model, CancellationToken ct = default)
  {
    try
    {
      if (model.End.HasValue && model.End.Value < model.Start)
      {
        return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, "End date cannot be before start date.");
      }

      var libraryIds = NormalizeLibraryIds(model.LibraryIds);

      var now = DateTimeOffset.UtcNow;
      var project = new ProjectItem
      {
        Title = model.Title.Trim(),
        Description = model.Description?.Trim() ?? string.Empty,
        Icon = model.Icon,
        Color = NormalizeColor(model.Color),
        Start = model.Start,
        End = model.End,
        OwnerUserId = actor.UserId,
        IsDeleted = false,
        CreatedAtUtc = now,
        UpdatedAtUtc = now
      };

      await _db.ProjectItems.AddAsync(project, ct);
      await _db.SaveChangesAsync(ct);

      if (libraryIds.Count > 0)
      {
        var validation = await ValidateLibraryOwnership(actor, libraryIds, ct);
        if (!validation.Success)
        {
          return ProjectResult<ProjectWithCounts>.Fail(validation.Failure, validation.Message);
        }

        await SetProjectLibraries(actor, project.Id, libraryIds, ct);
      }

      var full = await GetById(actor, project.Id, ct);
      await _activityLogService.LogAsync(
        actor.UserId,
        "project-created",
        "Created project",
        project.Title,
        project.Id,
        ct: ct);
      return full.Success
        ? full
        : ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, "Project created, but failed to load details.");
    }
    catch (Exception ex)
    {
      return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, $"Failed to create project: {ex.Message}");
    }
  }

  public async Task<ProjectResult<ProjectWithCounts>> Update(CurrentUser actor, UpdateProjectModel model, CancellationToken ct = default)
  {
    try
    {
      var project = await _db.ProjectItems
        .SingleOrDefaultAsync(x => x.Id == model.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (project is null)
      {
        return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.NotFound, "Project not found.");
      }

      if (model.Start.HasValue && model.End.HasValue && model.End.Value < model.Start.Value)
      {
        return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, "End date cannot be before start date.");
      }

      if (model.Start.HasValue)
      {
        project.Start = model.Start.Value;
      }

      if (model.End.HasValue)
      {
        if (model.End.Value < project.Start)
        {
          return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, "End date cannot be before start date.");
        }

        project.End = model.End;
      }

      if (model.Title is not null)
      {
        var title = model.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
          return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, "Title cannot be empty.");
        }

        project.Title = title;
      }

      if (model.Description is not null)
      {
        project.Description = model.Description.Trim();
      }

      if (model.Icon.HasValue)
      {
        project.Icon = model.Icon.Value;
      }

      if (model.Color is not null)
      {
        project.Color = NormalizeColor(model.Color);
      }

      if (model.LibraryIds is not null)
      {
        var inputLibraryIds = NormalizeLibraryIds(model.LibraryIds);
        IReadOnlyList<Guid> libraryIds;

        if (model.ReplaceLibraries)
        {
          libraryIds = inputLibraryIds;
        }
        else
        {
          var existingLibraryIds = await _db.LibraryItems
            .AsNoTracking()
            .Where(x => x.ProjectId == project.Id && x.OwnerUserId == actor.UserId && !x.IsDeleted)
            .Select(x => x.Id)
            .ToListAsync(ct);

          libraryIds = existingLibraryIds
            .Concat(inputLibraryIds)
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();
        }

        var validation = await ValidateLibraryOwnership(actor, libraryIds, ct);
        if (!validation.Success)
        {
          return ProjectResult<ProjectWithCounts>.Fail(validation.Failure, validation.Message);
        }

        await SetProjectLibraries(actor, project.Id, libraryIds, ct);
      }

      project.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _db.SaveChangesAsync(ct);

      await _activityLogService.LogAsync(
        actor.UserId,
        "project-updated",
        "Updated project",
        project.Title,
        project.Id,
        ct: ct);

      var full = await GetById(actor, project.Id, ct);
      return full.Success
        ? full
        : ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, "Project updated, but failed to load details.");
    }
    catch (Exception ex)
    {
      return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, $"Failed to update project: {ex.Message}");
    }
  }

  public async Task<ProjectResult<ProjectWithCounts>> GetById(CurrentUser actor, Guid projectId, CancellationToken ct = default)
  {
    try
    {
      var project = await _db.ProjectItems
        .AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (project is null)
      {
        return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.NotFound, "Project not found.");
      }

      var libs = await _db.LibraryItems
        .AsNoTracking()
        .Where(x => x.ProjectId == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted)
        .Select(x => new { x.Id, x.LibraryItemType })
        .ToListAsync(ct);

      var librariesCount = libs.Count(x => x.LibraryItemType != LibraryItemType.Note);
      var notesCount = libs.Count(x => x.LibraryItemType == LibraryItemType.Note);
      var latestProgress = await _db.AdaptiveProgressSnapshots
        .AsNoTracking()
        .Where(x => x.OwnerUserId == actor.UserId && x.ProjectId == projectId)
        .OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => new { x.ProgressScore, x.CreatedAtUtc })
        .FirstOrDefaultAsync(ct);

      return ProjectResult<ProjectWithCounts>.Ok(new ProjectWithCounts(
        project,
        librariesCount,
        notesCount,
        libs.Select(x => x.Id).ToList(),
        latestProgress?.ProgressScore ?? 0,
        latestProgress is null ? 0 : (int)Math.Round(latestProgress.ProgressScore, MidpointRounding.AwayFromZero),
        latestProgress?.CreatedAtUtc));
    }
    catch (Exception ex)
    {
      return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, $"Failed to get project: {ex.Message}");
    }
  }

  public async Task<ProjectResult<PaginatedProjectsResult>> List(CurrentUser actor, ProjectListQuery query, CancellationToken ct = default)
  {
    try
    {
      var page = Math.Max(1, query.Page);
      var pageSize = Math.Clamp(query.PageSize, 1, 100);

      var projectsQuery = _db.ProjectItems
        .AsNoTracking()
        .Where(x => x.OwnerUserId == actor.UserId && !x.IsDeleted);

      if (!string.IsNullOrWhiteSpace(query.Search))
      {
        var term = $"%{query.Search.Trim()}%";
        projectsQuery = projectsQuery.Where(x => EF.Functions.ILike(x.Title, term) || EF.Functions.ILike(x.Description, term));
      }

      var totalCount = await projectsQuery.CountAsync(ct);
      var pageProjects = await projectsQuery
        .OrderByDescending(x => x.UpdatedAtUtc)
        .Skip((page - 1) * pageSize)
        .Take(pageSize)
        .ToListAsync(ct);

      var projectIds = pageProjects.Select(x => x.Id).ToList();
      var linkedLibraries = await _db.LibraryItems
        .AsNoTracking()
        .Where(x => x.ProjectId.HasValue && projectIds.Contains(x.ProjectId.Value) && x.OwnerUserId == actor.UserId && !x.IsDeleted)
        .Select(x => new { x.Id, x.ProjectId, x.LibraryItemType })
        .ToListAsync(ct);

      var grouped = linkedLibraries
        .GroupBy(x => x.ProjectId!.Value)
        .ToDictionary(
          g => g.Key,
          g => new
          {
            LibrariesCount = g.Count(x => x.LibraryItemType != LibraryItemType.Note),
            NotesCount = g.Count(x => x.LibraryItemType == LibraryItemType.Note),
            LibraryIds = (IReadOnlyList<Guid>)g.Select(x => x.Id).ToList()
          });

      var latestProgressByProject = await _db.AdaptiveProgressSnapshots
        .AsNoTracking()
        .Where(x => x.OwnerUserId == actor.UserId && x.ProjectId.HasValue && projectIds.Contains(x.ProjectId.Value))
        .GroupBy(x => x.ProjectId!.Value)
        .Select(g => g
          .OrderByDescending(x => x.CreatedAtUtc)
          .Select(x => new
          {
            ProjectId = g.Key,
            x.ProgressScore,
            x.CreatedAtUtc
          })
          .First())
        .ToListAsync(ct);

      var progressLookup = latestProgressByProject.ToDictionary(
        x => x.ProjectId,
        x => new
        {
          x.ProgressScore,
          ProgressLevel = (int)Math.Round(x.ProgressScore, MidpointRounding.AwayFromZero),
          x.CreatedAtUtc
        });

      var items = pageProjects
        .Select(project =>
        {
          grouped.TryGetValue(project.Id, out var data);
          progressLookup.TryGetValue(project.Id, out var progress);
          return new ProjectWithCounts(
            project,
            data?.LibrariesCount ?? 0,
            data?.NotesCount ?? 0,
            data?.LibraryIds ?? Array.Empty<Guid>(),
            progress?.ProgressScore ?? 0,
            progress?.ProgressLevel ?? 0,
            progress?.CreatedAtUtc);
        })
        .ToList();

      return ProjectResult<PaginatedProjectsResult>.Ok(new PaginatedProjectsResult(items, totalCount, page, pageSize));
    }
    catch (Exception ex)
    {
      return ProjectResult<PaginatedProjectsResult>.Fail(ProjectFailure.Validation, $"Failed to list projects: {ex.Message}");
    }
  }

  public async Task<ProjectResult<ProjectItem>> Delete(CurrentUser actor, Guid projectId, CancellationToken ct = default)
  {
    try
    {
      var project = await _db.ProjectItems
        .SingleOrDefaultAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (project is null)
      {
        return ProjectResult<ProjectItem>.Fail(ProjectFailure.NotFound, "Project not found.");
      }

      await _db.LibraryItems
        .Where(x => x.ProjectId == projectId && x.OwnerUserId == actor.UserId)
        .ExecuteUpdateAsync(x => x.SetProperty(i => i.ProjectId, (Guid?)null), ct);

      _db.ProjectItems.Remove(project);
      await _db.SaveChangesAsync(ct);

      await _activityLogService.LogAsync(
        actor.UserId,
        "project-deleted",
        "Deleted project",
        project.Title,
        null,
        ct: ct);

      return ProjectResult<ProjectItem>.Ok(project, "Project permanently deleted.");
    }
    catch (Exception ex)
    {
      return ProjectResult<ProjectItem>.Fail(ProjectFailure.Validation, $"Failed to delete project: {ex.Message}");
    }
  }

  public async Task<ProjectResult<ProjectWithCounts>> DetachLibrary(CurrentUser actor, Guid projectId, Guid libraryItemId, CancellationToken ct = default)
  {
    try
    {
      var project = await _db.ProjectItems
        .AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (project is null)
      {
        return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.NotFound, "Project not found.");
      }

      var library = await _db.LibraryItems
        .SingleOrDefaultAsync(x =>
          x.Id == libraryItemId &&
          x.OwnerUserId == actor.UserId &&
          !x.IsDeleted &&
          x.ProjectId == projectId, ct);

      if (library is null)
      {
        return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.NotFound, "Library item is not attached to this project.");
      }

      library.ProjectId = null;
      library.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _db.SaveChangesAsync(ct);

      await _activityLogService.LogAsync(
        actor.UserId,
        "project-library-detached",
        "Removed library from project",
        library.Title,
        projectId,
        libraryItemId,
        ct: ct);

      return await GetById(actor, projectId, ct);
    }
    catch (Exception ex)
    {
      return ProjectResult<ProjectWithCounts>.Fail(ProjectFailure.Validation, $"Failed to remove library from project: {ex.Message}");
    }
  }

  public async Task<ProjectResult<PaginatedAvailableLibrariesResult>> ListAvailableLibraries(CurrentUser actor, AvailableProjectLibrariesQuery query, CancellationToken ct = default)
  {
    try
    {
      var page = Math.Max(1, query.Page);
      var pageSize = Math.Clamp(query.PageSize, 1, 100);

      var librariesQuery = _db.LibraryItems
        .AsNoTracking()
        .Where(x =>
          x.OwnerUserId == actor.UserId &&
          !x.IsDeleted &&
          (!x.ProjectId.HasValue || (query.ProjectId.HasValue && x.ProjectId == query.ProjectId.Value)));

      librariesQuery = ApplyLibraryFilter(librariesQuery, query.Filter);

      if (!string.IsNullOrWhiteSpace(query.Search))
      {
        var term = $"%{query.Search.Trim()}%";
        librariesQuery = librariesQuery.Where(x => EF.Functions.ILike(x.Title, term) || EF.Functions.ILike(x.Content, term) || EF.Functions.ILike(x.Url, term));
      }

      var totalCount = await librariesQuery.CountAsync(ct);
      var libraries = await librariesQuery
        .OrderByDescending(x => x.UpdatedAtUtc)
        .Skip((page - 1) * pageSize)
        .Take(pageSize)
        .Select(x => new AvailableProjectLibraryItem(x.Id, x.Title, x.LibraryItemType, x.ProjectId, x.UpdatedAtUtc))
        .ToListAsync(ct);

      return ProjectResult<PaginatedAvailableLibrariesResult>.Ok(new PaginatedAvailableLibrariesResult(libraries, totalCount, page, pageSize));
    }
    catch (Exception ex)
    {
      return ProjectResult<PaginatedAvailableLibrariesResult>.Fail(ProjectFailure.Validation, $"Failed to list available libraries: {ex.Message}");
    }
  }

  public async Task<ProjectResult<PaginatedAvailableLibrariesResult>> ListProjectLibraries(CurrentUser actor, ProjectLibrariesQuery query, CancellationToken ct = default)
  {
    try
    {
      var projectExists = await _db.ProjectItems
        .AnyAsync(x => x.Id == query.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

      if (!projectExists)
      {
        return ProjectResult<PaginatedAvailableLibrariesResult>.Fail(ProjectFailure.NotFound, "Project not found.");
      }

      var page = Math.Max(1, query.Page);
      var pageSize = Math.Clamp(query.PageSize, 1, 100);

      var librariesQuery = _db.LibraryItems
        .AsNoTracking()
        .Where(x =>
          x.OwnerUserId == actor.UserId &&
          !x.IsDeleted &&
          x.ProjectId == query.ProjectId);

      librariesQuery = ApplyLibraryFilter(librariesQuery, query.Filter);

      if (!string.IsNullOrWhiteSpace(query.Search))
      {
        var term = $"%{query.Search.Trim()}%";
        librariesQuery = librariesQuery.Where(x => EF.Functions.ILike(x.Title, term) || EF.Functions.ILike(x.Content, term) || EF.Functions.ILike(x.Url, term));
      }

      var totalCount = await librariesQuery.CountAsync(ct);
      var libraries = await librariesQuery
        .OrderByDescending(x => x.UpdatedAtUtc)
        .Skip((page - 1) * pageSize)
        .Take(pageSize)
        .Select(x => new AvailableProjectLibraryItem(x.Id, x.Title, x.LibraryItemType, x.ProjectId, x.UpdatedAtUtc))
        .ToListAsync(ct);

      return ProjectResult<PaginatedAvailableLibrariesResult>.Ok(new PaginatedAvailableLibrariesResult(libraries, totalCount, page, pageSize));
    }
    catch (Exception ex)
    {
      return ProjectResult<PaginatedAvailableLibrariesResult>.Fail(ProjectFailure.Validation, $"Failed to list project libraries: {ex.Message}");
    }
  }

  private async Task<(bool Success, ProjectFailure Failure, string Message)> ValidateLibraryOwnership(CurrentUser actor, IReadOnlyList<Guid> libraryIds, CancellationToken ct)
  {
    if (libraryIds.Count == 0)
    {
      return (true, ProjectFailure.None, "OK");
    }

    var selectedTypes = await _db.LibraryItems
      .Where(x => libraryIds.Contains(x.Id) && x.OwnerUserId == actor.UserId && !x.IsDeleted)
      .Select(x => x.LibraryItemType)
      .ToListAsync(ct);

    if (selectedTypes.Count != libraryIds.Count)
    {
      return (false, ProjectFailure.Validation, "One or more libraries are invalid, deleted, or not owned by the user.");
    }

    var nonNoteCount = selectedTypes.Count(x => x != LibraryItemType.Note);
    if (nonNoteCount > MaxLibrariesPerProject)
    {
      return (false, ProjectFailure.Validation, $"A project can contain at most {MaxLibrariesPerProject} non-note libraries.");
    }

    return (true, ProjectFailure.None, "OK");
  }

  private async Task SetProjectLibraries(CurrentUser actor, Guid projectId, IReadOnlyList<Guid> libraryIds, CancellationToken ct)
  {
    var currentlyAttachedIds = await _db.LibraryItems
      .AsNoTracking()
      .Where(x => x.ProjectId == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted)
      .Select(x => x.Id)
      .ToListAsync(ct);

    var newlyAttachedIds = libraryIds
      .Except(currentlyAttachedIds)
      .ToList();

    await _db.LibraryItems
      .Where(x => x.ProjectId == projectId && x.OwnerUserId == actor.UserId)
      .ExecuteUpdateAsync(x => x.SetProperty(i => i.ProjectId, (Guid?)null), ct);

    if (libraryIds.Count > 0)
    {
      await _db.LibraryItems
        .Where(x => libraryIds.Contains(x.Id) && x.OwnerUserId == actor.UserId)
        .ExecuteUpdateAsync(x => x.SetProperty(i => i.ProjectId, (Guid?)projectId), ct);
    }

    if (newlyAttachedIds.Count > 0)
    {
      foreach (var libraryId in newlyAttachedIds)
      {
        await _ingestionService.IngestAsync(libraryId, actor.UserId, ct);
        await _insightService.EnqueueAsync(libraryId, actor.UserId, ct);
      }
    }
  }

  private static IReadOnlyList<Guid> NormalizeLibraryIds(IReadOnlyList<Guid>? libraryIds)
    => (libraryIds ?? Array.Empty<Guid>())
      .Where(x => x != Guid.Empty)
      .Distinct()
      .ToList();

  private static string NormalizeColor(string? color)
  {
    if (string.IsNullOrWhiteSpace(color))
    {
      return "10b981";
    }

    var normalized = color.Trim().TrimStart('#');
    return normalized.Length > 6 ? normalized[..6] : normalized;
  }

  private static IQueryable<LibraryItem> ApplyLibraryFilter(IQueryable<LibraryItem> query, ProjectLibraryFilter filter)
  {
    return filter switch
    {
      ProjectLibraryFilter.NotesOnly => query.Where(x => x.LibraryItemType == LibraryItemType.Note),
      ProjectLibraryFilter.ExcludeNotes => query.Where(x => x.LibraryItemType != LibraryItemType.Note),
      _ => query
    };
  }
}
