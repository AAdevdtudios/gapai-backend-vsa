using Core.Domain.Entities;
using Core.Domain.Entities.Admin;
using Core.Infrastructure;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Admin;
using System.Text.Json;
using Core.Infrastructure.Logging;
using Core.Infrastructure.Persistence.Support;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Core.Features.Admin;

internal static class AdminEndpointHelpers
{
  public static async Task<CurrentUser?> RequireAdminAsync(HttpContext httpContext, ClaimsPrincipal user, CancellationToken ct)
  {
    var actor = user.ToCurrentUser();
    if (actor is null)
    {
      httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await httpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return null;
    }

    if (!actor.IsAdmin)
    {
      httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await httpContext.WriteErrorAsync("Admin role required.", ct: ct);
      return null;
    }

    return actor;
  }

  public static async Task<CurrentUser?> RequireSuperAdminAsync(HttpContext httpContext, ClaimsPrincipal user, CancellationToken ct)
  {
    var actor = user.ToCurrentUser();
    if (actor is null)
    {
      httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await httpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return null;
    }

    if (!string.Equals(actor.Role, "superadmin", StringComparison.OrdinalIgnoreCase))
    {
      httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await httpContext.WriteErrorAsync("Superadmin role required.", ct: ct);
      return null;
    }

    return actor;
  }

  public static async Task<CurrentUser?> RequireAdminFeatureAsync(
    HttpContext httpContext,
    ClaimsPrincipal user,
    AdminPermissionService permissionService,
    string featureKey,
    CancellationToken ct)
  {
    var actor = user.ToCurrentUser();
    if (actor is null)
    {
      httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await httpContext.WriteErrorAsync("Unauthorized", ct: ct);
      return null;
    }

    if (!await permissionService.HasFeatureAsync(actor.UserId, featureKey, ct))
    {
      httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
      await httpContext.WriteErrorAsync("Missing required admin permission.", ct: ct);
      return null;
    }

    return actor;
  }

  public static Task WriteBadRequest(HttpContext context, string message, CancellationToken ct)
  {
    context.Response.StatusCode = StatusCodes.Status400BadRequest;
    return context.WriteErrorAsync(message, ct: ct);
  }
}

// 1) Admin user management
public sealed class AdminListUsersEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminListUsersRequest, PagedResponse<AdminUserListItem>>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/users");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminListUsersRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.ListUsersAsync(req.Search, req.Plan, req.Status, req.JoinedFrom, req.JoinedTo, req.ActiveFrom, req.ActiveTo, req.Page, req.PageSize, req.SortBy, req.SortDirection, ct);
    if (!result.Success || result.Data is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class AdminGetUserEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest, AdminUserDetail>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/users/{userId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.GetUserDetailAsync(req.UserId, ct);
    if (!result.Success || result.Data is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class AdminPatchUserStatusEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchUserStatusRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/users/{userId:guid}/status");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchUserStatusRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.SetUserSuspendedAsync(actor, req.UserId, req.Suspended, ct);
    if (!result.Success)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(new { req.UserId, req.Suspended }, ct);
  }
}

public sealed class AdminResetSessionsEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/users/{userId:guid}/reset-sessions");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.ResetUserSessionsAsync(actor, req.UserId, ct);
    if (!result.Success)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(new { req.UserId, reset = true }, ct);
  }
}

public sealed class AdminForceLogoutEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/users/{userId:guid}/force-logout");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.ForceLogoutUserAsync(actor, req.UserId, ct);
    if (!result.Success)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(new { req.UserId, forcedLogout = true }, ct);
  }
}

public sealed class AdminUnlockUserEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/users/{userId:guid}/unlock");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.UnlockUserAsync(actor, req.UserId, ct);
    if (!result.Success)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(new { userId = req.UserId, unlocked = true }, ct);
  }
}

public sealed class AdminUserUsageEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/users/{userId:guid}/usage");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.GetUserUsageAsync(req.UserId, ct);
    if (!result.Success || result.Data is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class AdminUserAuditEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/users/{userId:guid}/audit");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.UsersManage, ct);
    if (actor is null) return;

    var result = await _adminService.GetUserAuditAsync(req.UserId, ct);
    if (!result.Success || result.Data is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(new { userId = req.UserId, items = result.Data }, ct);
  }
}

// 2) Platform overview
public sealed class AdminOverviewEndpoint(AdminService adminService) : Endpoint<AdminOverviewRequest, AdminOverviewResponse>
{
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Get("/admin/overview");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminOverviewRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var range = string.IsNullOrWhiteSpace(req.Range) ? "30d" : req.Range.Trim().ToLowerInvariant();
    var result = await _adminService.GetOverviewAsync(range, ct);
    if (!result.Success || result.Data is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

// 3) Project moderation
public sealed class AdminListProjectsEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminListProjectsRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/projects");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminListProjectsRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);

    var query = _db.ProjectItems.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(req.Search))
    {
      var term = $"%{req.Search.Trim()}%";
      query = query.Where(x => EF.Functions.ILike(x.Title, term) || EF.Functions.ILike(x.Description, term));
    }

    if (req.OwnerUserId.HasValue)
    {
      query = query.Where(x => x.OwnerUserId == req.OwnerUserId.Value);
    }

    query = (req.SortBy?.ToLowerInvariant(), req.SortDirection?.ToLowerInvariant()) switch
    {
      ("title", "asc") => query.OrderBy(x => x.Title),
      ("title", "desc") => query.OrderByDescending(x => x.Title),
      (_, "asc") => query.OrderBy(x => x.UpdatedAtUtc),
      _ => query.OrderByDescending(x => x.UpdatedAtUtc)
    };

    var total = await query.CountAsync(ct);
    var items = await query.Skip((page - 1) * pageSize).Take(pageSize)
      .Select(x => new
      {
        x.Id,
        x.Title,
        x.Description,
        x.OwnerUserId,
        x.IsDeleted,
        x.CreatedAtUtc,
        x.UpdatedAtUtc
      })
      .ToListAsync(ct);

    await Send.OkAsync(new PagedResponse<object>(items.Count, total, page, pageSize, items.Cast<object>().ToList()), ct);
  }
}

public sealed class AdminGetProjectEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminProjectByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/projects/{projectId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminProjectByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var project = await _db.ProjectItems.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.ProjectId, ct);
    if (project is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Project not found.", ct: ct);
      return;
    }

    var libraries = await _db.LibraryItems.AsNoTracking().Where(x => x.ProjectId == req.ProjectId && !x.IsDeleted).ToListAsync(ct);
    await Send.OkAsync(new
    {
      project,
      libraryCount = libraries.Count,
      noteCount = libraries.Count(x => x.LibraryItemType == LibraryItemType.Note),
      docsCount = libraries.Count(x => x.LibraryItemType == LibraryItemType.Docs)
    }, ct);
  }
}

public sealed class AdminPatchProjectEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchProjectRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/projects/{projectId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchProjectRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var project = await _db.ProjectItems.SingleOrDefaultAsync(x => x.Id == req.ProjectId, ct);
    if (project is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Project not found.", ct);
      return;
    }

    var before = new { project.IsDeleted, project.UpdatedAtUtc };
    if (req.Archived.HasValue)
    {
      project.IsDeleted = req.Archived.Value;
    }

    project.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "project.patch", "Project", project.Id.ToString("D"), before, new { project.IsDeleted, project.UpdatedAtUtc }, ct);

    await Send.OkAsync(new { project.Id, project.IsDeleted }, ct);
  }
}

public sealed class AdminDeleteProjectEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminProjectByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Delete("/admin/projects/{projectId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminProjectByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var project = await _db.ProjectItems.SingleOrDefaultAsync(x => x.Id == req.ProjectId, ct);
    if (project is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Project not found.", ct);
      return;
    }

    var before = new { project.Id, project.Title };
    await _db.LibraryItems.Where(x => x.ProjectId == project.Id).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ProjectId, (Guid?)null), ct);
    _db.ProjectItems.Remove(project);
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "project.delete", "Project", req.ProjectId.ToString("D"), before, new { deleted = true }, ct);
    await Send.OkAsync(new { req.ProjectId, deleted = true }, ct);
  }
}

public sealed class AdminProjectActivityEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminProjectByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/projects/{projectId:guid}/activity");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminProjectByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var items = await _db.ActivityLogs.AsNoTracking()
      .Where(x => x.ProjectId == req.ProjectId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Take(100)
      .ToListAsync(ct);

    await Send.OkAsync(new { projectId = req.ProjectId, count = items.Count, items }, ct);
  }
}

public sealed class AdminProjectAdaptiveUsageEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminProjectByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/projects/{projectId:guid}/adaptive-usage");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminProjectByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var signals = await _db.AdaptiveProgressSignals.AsNoTracking()
      .Where(x => x.ProjectId == req.ProjectId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Take(200)
      .ToListAsync(ct);

    await Send.OkAsync(new
    {
      projectId = req.ProjectId,
      total = signals.Count,
      bySource = signals.GroupBy(x => x.Source.ToString()).Select(g => new { source = g.Key, count = g.Count() }).ToList(),
      items = signals.Select(x => new { x.Id, source = x.Source.ToString(), x.AccuracyScore, x.DifficultyToleranceScore, x.CreatedAtUtc }).ToList()
    }, ct);
  }
}

// 4) Library moderation
public sealed class AdminListLibraryItemsEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminListLibraryItemsRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/library/items");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminListLibraryItemsRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);

    var query = _db.LibraryItems.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(req.Search))
    {
      var term = $"%{req.Search.Trim()}%";
      query = query.Where(x => EF.Functions.ILike(x.Title, term) || EF.Functions.ILike(x.Content, term));
    }

    if (req.OwnerUserId.HasValue)
    {
      query = query.Where(x => x.OwnerUserId == req.OwnerUserId.Value);
    }

    if (!string.IsNullOrWhiteSpace(req.Type) && Enum.TryParse<LibraryItemType>(req.Type, true, out var type))
    {
      query = query.Where(x => x.LibraryItemType == type);
    }

    if (!string.IsNullOrWhiteSpace(req.Status))
    {
      if (req.Status.Equals("deleted", StringComparison.OrdinalIgnoreCase)) query = query.Where(x => x.IsDeleted);
      if (req.Status.Equals("active", StringComparison.OrdinalIgnoreCase)) query = query.Where(x => !x.IsDeleted);
    }

    var total = await query.CountAsync(ct);
    var items = await query.OrderByDescending(x => x.UpdatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new
      {
        x.Id,
        x.Title,
        type = x.LibraryItemType.ToString(),
        x.OwnerUserId,
        x.ProjectId,
        x.IsDeleted,
        processingStatus = x.ContentProcessedAtUtc.HasValue ? "processed" : "pending",
        fileSize = 0,
        linkedProjectIds = x.ProjectId.HasValue ? new[] { x.ProjectId.Value } : Array.Empty<Guid>(),
        linkedProjectCount = x.ProjectId.HasValue ? 1 : 0,
        moderationStatus = x.IsDeleted ? "deleted" : "active",
        x.CreatedAtUtc,
        x.UpdatedAtUtc
      })
      .ToListAsync(ct);

    await Send.OkAsync(new PagedResponse<object>(items.Count, total, page, pageSize, items.Cast<object>().ToList()), ct);
  }
}

public sealed class AdminGetLibraryItemEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminLibraryByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/library/items/{libraryItemId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminLibraryByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var item = await _db.LibraryItems.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.LibraryItemId, ct);
    if (item is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Library item not found.", ct: ct);
      return;
    }

    await Send.OkAsync(new
    {
      item,
      processingStatus = item.ContentProcessedAtUtc.HasValue ? "processed" : "pending",
      fileSize = 0,
      linkedProjectIds = item.ProjectId.HasValue ? new[] { item.ProjectId.Value } : Array.Empty<Guid>(),
      linkedProjectCount = item.ProjectId.HasValue ? 1 : 0,
      moderationStatus = item.IsDeleted ? "deleted" : "active"
    }, ct);
  }
}

public sealed class AdminPatchLibraryItemEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchLibraryRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/library/items/{libraryItemId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchLibraryRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var item = await _db.LibraryItems.SingleOrDefaultAsync(x => x.Id == req.LibraryItemId, ct);
    if (item is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Library item not found.", ct);
      return;
    }

    var before = new { item.IsDeleted, item.DocsUrl };
    if (req.IsDeleted.HasValue) item.IsDeleted = req.IsDeleted.Value;
    if (req.RemoveBrokenUploadLink == true) item.DocsUrl = string.Empty;
    item.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "library.patch", "LibraryItem", item.Id.ToString("D"), before, new { item.IsDeleted, item.DocsUrl }, ct);

    await Send.OkAsync(new { item.Id, item.IsDeleted, item.DocsUrl }, ct);
  }
}

public sealed class AdminDeleteLibraryItemEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminLibraryByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Delete("/admin/library/items/{libraryItemId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminLibraryByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var item = await _db.LibraryItems.SingleOrDefaultAsync(x => x.Id == req.LibraryItemId, ct);
    if (item is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Library item not found.", ct);
      return;
    }

    var before = new { item.Id, item.Title };
    _db.LibraryItems.Remove(item);
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "library.delete", "LibraryItem", req.LibraryItemId.ToString("D"), before, new { deleted = true }, ct);
    await Send.OkAsync(new { req.LibraryItemId, deleted = true }, ct);
  }
}

public sealed class AdminBulkModerationEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminBulkModerationRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/library/items/bulk-moderation");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminBulkModerationRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var ids = req.LibraryItemIds?.Where(x => x != Guid.Empty).Distinct().ToList() ?? new List<Guid>();
    if (ids.Count == 0)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "libraryItemIds is required.", ct);
      return;
    }

    await _db.LibraryItems
      .Where(x => ids.Contains(x.Id))
      .ExecuteUpdateAsync(setters => setters
        .SetProperty(x => x.IsDeleted, req.IsDeleted)
        .SetProperty(x => x.UpdatedAtUtc, DateTimeOffset.UtcNow), ct);

    await _adminService.WriteAuditAsync(actor, "library.bulk-moderation", "LibraryItem", string.Join(',', ids), null, new { req.IsDeleted, count = ids.Count }, ct);
    await Send.OkAsync(new { count = ids.Count, req.IsDeleted }, ct);
  }
}

public sealed class AdminRemoveBrokenUploadLinkEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminLibraryByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/library/items/{libraryItemId:guid}/remove-broken-upload-link");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminLibraryByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.ContentModeration, ct);
    if (actor is null) return;

    var item = await _db.LibraryItems.SingleOrDefaultAsync(x => x.Id == req.LibraryItemId, ct);
    if (item is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Library item not found.", ct);
      return;
    }

    var before = new { item.DocsUrl };
    item.DocsUrl = string.Empty;
    item.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "library.remove-broken-upload-link", "LibraryItem", item.Id.ToString("D"), before, new { item.DocsUrl }, ct);
    await Send.OkAsync(new { item.Id, item.DocsUrl }, ct);
  }
}

// 5) AI telemetry
public sealed class AdminAiUsageEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminAiUsageRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/ai/usage");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAiUsageRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.AiTelemetry, ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);
    var from = req.Range?.ToLowerInvariant() switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

    var query = _db.AdaptiveProgressSignals.AsNoTracking().Where(x => x.CreatedAtUtc >= from);
    if (req.UserId.HasValue) query = query.Where(x => x.OwnerUserId == req.UserId.Value);

    var total = await query.CountAsync(ct);
    var items = await query.OrderByDescending(x => x.CreatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => (object)new
      {
        x.Id,
        x.OwnerUserId,
        endpoint = x.Source.ToString(),
        tier = "unknown",
        x.CreatedAtUtc,
        traceId = string.Empty,
        metadata = x.MetadataJson
      })
      .ToListAsync(ct);

    await Send.OkAsync(new PagedResponse<object>(items.Count, total, page, pageSize, items), ct);
  }
}

public sealed class AdminAiErrorsEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminAiErrorsRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/ai/errors");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAiErrorsRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.AiTelemetry, ct);
    if (actor is null) return;

    var from = req.Range?.ToLowerInvariant() switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

    var query = _db.SystemErrorLogs.AsNoTracking().Where(x => x.LastSeenUtc >= from && x.Endpoint.ToLower().Contains("ai"));
    if (!string.IsNullOrWhiteSpace(req.Endpoint)) query = query.Where(x => x.Endpoint == req.Endpoint);

    var items = await query.OrderByDescending(x => x.LastSeenUtc)
      .Select(x => new
      {
        x.Service,
        x.Endpoint,
        tier = "unknown",
        x.ErrorCode,
        x.Message,
        x.Count,
        x.LastSeenUtc,
        x.TraceId,
        x.MetadataJson
      })
      .ToListAsync(ct);

    await Send.OkAsync(new { count = items.Count, items }, ct);
  }
}

public sealed class AdminAiErrorsTopEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminRangeRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/ai/errors/top");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRangeRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.AiTelemetry, ct);
    if (actor is null) return;

    var from = req.Range?.ToLowerInvariant() switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

    var items = await _db.SystemErrorLogs.AsNoTracking()
      .Where(x => x.LastSeenUtc >= from && x.Endpoint.ToLower().Contains("ai"))
      .GroupBy(x => new { x.Endpoint, x.ErrorCode })
      .Select(g => new { g.Key.Endpoint, g.Key.ErrorCode, count = g.Sum(x => x.Count), lastSeenUtc = g.Max(x => x.LastSeenUtc) })
      .OrderByDescending(x => x.count)
      .Take(20)
      .ToListAsync(ct);

    await Send.OkAsync(new { count = items.Count, items }, ct);
  }
}

// 6) Subscription admin
public sealed class AdminSubscriptionUsersEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminSubscriptionUsersRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/subscription/users");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminSubscriptionUsersRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);

    var query = _db.Users.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(req.Search))
    {
      var term = $"%{req.Search.Trim()}%";
      query = query.Where(x => EF.Functions.ILike(x.Email, term) || EF.Functions.ILike(x.DisplayName, term));
    }

    var projected = query.Join(_db.UserSubscriptions.AsNoTracking(), u => u.Id, s => s.UserId, (u, s) => new { u, s });
    if (!string.IsNullOrWhiteSpace(req.Plan)) projected = projected.Where(x => x.s.PlanCode == req.Plan);

    var total = await projected.CountAsync(ct);
    var items = await projected.OrderByDescending(x => x.s.UpdatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new
      {
        userId = x.u.Id,
        x.u.Email,
        x.u.DisplayName,
        x.s.PlanCode,
        x.s.DiscountPercent,
        unlimitedTesting = x.s.IsTestingOverride,
        x.s.CurrentPeriodStartUtc,
        x.s.CurrentPeriodEndUtc
      })
      .ToListAsync(ct);

    await Send.OkAsync(new PagedResponse<object>(items.Count, total, page, pageSize, items.Cast<object>().ToList()), ct);
  }
}

public sealed class AdminGetSubscriptionUserEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/subscription/users/{userId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    var item = await _db.UserSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == req.UserId, ct);
    if (item is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Subscription not found.", ct: ct);
      return;
    }

    var plan = await _db.SubscriptionPlans.AsNoTracking().SingleAsync(x => x.Code == item.PlanCode, ct);
    await Send.OkAsync(new
    {
      req.UserId,
      item.PlanCode,
      plan.Name,
      plan.MonthlyQuestionLimit,
      plan.MonthlyEssayLimit,
      plan.DocumentLimit,
      plan.MonthlyProcessedPageLimit,
      item.DiscountPercent,
      unlimitedTesting = item.IsTestingOverride,
      item.CurrentPeriodStartUtc,
      item.CurrentPeriodEndUtc
    }, ct);
  }
}

public sealed class AdminPatchSubscriptionUserEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchSubscriptionUserRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/subscription/users/{userId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchSubscriptionUserRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    var sub = await _db.UserSubscriptions.SingleOrDefaultAsync(x => x.UserId == req.UserId, ct);
    if (sub is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Subscription not found.", ct);
      return;
    }

    var before = new { sub.PlanCode, sub.DiscountPercent, unlimitedTesting = sub.IsTestingOverride };
    if (!string.IsNullOrWhiteSpace(req.PlanCode)) sub.PlanCode = req.PlanCode.Trim().ToLowerInvariant();
    if (req.DiscountPercent.HasValue) sub.DiscountPercent = Math.Clamp(req.DiscountPercent.Value, 0, 100);
    if (req.UnlimitedTesting.HasValue) sub.IsTestingOverride = req.UnlimitedTesting.Value;
    sub.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "subscription.patch", "UserSubscription", req.UserId.ToString("D"), before, new { sub.PlanCode, sub.DiscountPercent, unlimitedTesting = sub.IsTestingOverride }, ct);

    await Send.OkAsync(new { req.UserId, sub.PlanCode, sub.DiscountPercent, unlimitedTesting = sub.IsTestingOverride }, ct);
  }
}

public sealed class AdminResetMonthlyCountersEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminUserByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/subscription/users/{userId:guid}/reset-monthly-counters");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminUserByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    var sub = await _db.UserSubscriptions.SingleOrDefaultAsync(x => x.UserId == req.UserId, ct);
    if (sub is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Subscription not found.", ct);
      return;
    }

    var now = DateTimeOffset.UtcNow;
    sub.CurrentPeriodStartUtc = now;
    sub.CurrentPeriodEndUtc = now.AddMonths(1);
    sub.UpdatedAtUtc = now;
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "subscription.reset-monthly-counters", "UserSubscription", req.UserId.ToString("D"), null, new { sub.CurrentPeriodStartUtc, sub.CurrentPeriodEndUtc }, ct);
    await Send.OkAsync(new { req.UserId, reset = true, sub.CurrentPeriodStartUtc, sub.CurrentPeriodEndUtc }, ct);
  }
}

public sealed class AdminTemporaryOverrideEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminTemporaryOverrideRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/subscription/users/{userId:guid}/temporary-override");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTemporaryOverrideRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.BillingManage, ct);
    if (actor is null) return;

    var sub = await _db.UserSubscriptions.SingleOrDefaultAsync(x => x.UserId == req.UserId, ct);
    if (sub is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Subscription not found.", ct);
      return;
    }

    var before = new { sub.DiscountPercent, unlimitedTesting = sub.IsTestingOverride };
    if (req.DiscountPercent.HasValue) sub.DiscountPercent = Math.Clamp(req.DiscountPercent.Value, 0, 100);
    if (req.UnlimitedTesting.HasValue) sub.IsTestingOverride = req.UnlimitedTesting.Value;
    sub.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "subscription.temporary-override", "UserSubscription", req.UserId.ToString("D"), before, new { sub.DiscountPercent, unlimitedTesting = sub.IsTestingOverride }, ct);
    await Send.OkAsync(new { req.UserId, sub.DiscountPercent, unlimitedTesting = sub.IsTestingOverride }, ct);
  }
}

// 7) Support tickets
public sealed class AdminListSupportTicketsEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminSupportTicketsQuery>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/support/tickets");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminSupportTicketsQuery req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SupportManage, ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);

    var query = _db.SupportTickets.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(req.Status)) query = query.Where(x => x.Status == req.Status);
    if (!string.IsNullOrWhiteSpace(req.Priority)) query = query.Where(x => x.Priority == req.Priority);
    if (req.Assignee.HasValue) query = query.Where(x => x.AssigneeUserId == req.Assignee.Value);
    if (req.UserId.HasValue) query = query.Where(x => x.OwnerUserId == req.UserId.Value);
    if (!string.IsNullOrWhiteSpace(req.Module)) query = query.Where(x => x.Module == req.Module);

    var total = await query.CountAsync(ct);
    var items = await query.OrderByDescending(x => x.UpdatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new SupportTicketDto(x.Id, x.OwnerUserId, x.AssigneeUserId, x.Title, x.Description, x.Module, x.Priority, x.Status, x.SlaTargetUtc, x.SlaBreached, x.ResolutionReason, x.CreatedAtUtc, x.UpdatedAtUtc))
      .ToListAsync(ct);

    await Send.OkAsync(new PagedResponse<SupportTicketDto>(items.Count, total, page, pageSize, items), ct);
  }
}

public sealed class AdminGetSupportTicketEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminTicketByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/support/tickets/{ticketId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTicketByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SupportManage, ct);
    if (actor is null) return;

    var ticket = await _db.SupportTickets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.TicketId, ct);
    if (ticket is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Ticket not found.", ct: ct);
      return;
    }

    var notes = await _db.SupportTicketNotes.AsNoTracking().Where(x => x.TicketId == req.TicketId).OrderByDescending(x => x.CreatedAtUtc)
      .Select(x => new SupportTicketNoteDto(x.Id, x.TicketId, x.AuthorUserId, x.Note, x.IsInternal, x.CreatedAtUtc))
      .ToListAsync(ct);

    await Send.OkAsync(new { ticket, notes }, ct);
  }
}

public sealed class AdminCreateSupportTicketEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<CreateSupportTicketRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/support/tickets");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CreateSupportTicketRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SupportManage, ct);
    if (actor is null) return;

    var ticket = new SupportTicket
    {
      OwnerUserId = req.UserId,
      Title = req.Title.Trim(),
      Description = req.Description.Trim(),
      Module = string.IsNullOrWhiteSpace(req.Module) ? "General" : req.Module.Trim(),
      Priority = string.IsNullOrWhiteSpace(req.Priority) ? "medium" : req.Priority.Trim().ToLowerInvariant(),
      Status = "open",
      SlaTargetUtc = req.SlaTargetUtc,
      SlaBreached = req.SlaTargetUtc.HasValue && req.SlaTargetUtc.Value < DateTimeOffset.UtcNow
    };

    await _db.SupportTickets.AddAsync(ticket, ct);
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "support.ticket.create", "SupportTicket", ticket.Id.ToString("D"), null, new { ticket.OwnerUserId, ticket.Status, ticket.Priority }, ct);
    await Send.OkAsync(ticket, ct);
  }
}

public sealed class AdminPatchSupportTicketEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchSupportTicketRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/support/tickets/{ticketId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchSupportTicketRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SupportManage, ct);
    if (actor is null) return;

    var ticket = await _db.SupportTickets.SingleOrDefaultAsync(x => x.Id == req.TicketId, ct);
    if (ticket is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Ticket not found.", ct);
      return;
    }

    var before = new { ticket.Status, ticket.Priority, ticket.AssigneeUserId, ticket.ResolutionReason, ticket.SlaTargetUtc };
    if (!string.IsNullOrWhiteSpace(req.Status)) ticket.Status = req.Status.Trim().ToLowerInvariant();
    if (!string.IsNullOrWhiteSpace(req.Priority)) ticket.Priority = req.Priority.Trim().ToLowerInvariant();
    if (req.AssigneeUserId.HasValue) ticket.AssigneeUserId = req.AssigneeUserId.Value;
    if (!string.IsNullOrWhiteSpace(req.ResolutionReason)) ticket.ResolutionReason = req.ResolutionReason.Trim();
    if (req.SlaTargetUtc.HasValue) ticket.SlaTargetUtc = req.SlaTargetUtc.Value;
    ticket.SlaBreached = ticket.SlaTargetUtc.HasValue && ticket.SlaTargetUtc.Value < DateTimeOffset.UtcNow && ticket.Status != "resolved";
    ticket.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "support.ticket.patch", "SupportTicket", ticket.Id.ToString("D"), before, new { ticket.Status, ticket.Priority, ticket.AssigneeUserId, ticket.ResolutionReason, ticket.SlaTargetUtc }, ct);

    await Send.OkAsync(ticket, ct);
  }
}

public sealed class AdminTicketNoteEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminTicketNoteRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/support/tickets/{ticketId:guid}/notes");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTicketNoteRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SupportManage, ct);
    if (actor is null) return;

    var ticket = await _db.SupportTickets.SingleOrDefaultAsync(x => x.Id == req.TicketId, ct);
    if (ticket is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Ticket not found.", ct);
      return;
    }

    var note = new SupportTicketNote
    {
      TicketId = req.TicketId,
      AuthorUserId = actor.UserId,
      Note = req.Note.Trim(),
      IsInternal = req.IsInternal
    };

    await _db.SupportTicketNotes.AddAsync(note, ct);
    ticket.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "support.ticket.note", "SupportTicket", ticket.Id.ToString("D"), null, new { note.Id, note.IsInternal }, ct);
    await Send.OkAsync(note, ct);
  }
}

public sealed class AdminTicketAssignEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminTicketAssignRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/support/tickets/{ticketId:guid}/assign");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTicketAssignRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SupportManage, ct);
    if (actor is null) return;

    var ticket = await _db.SupportTickets.SingleOrDefaultAsync(x => x.Id == req.TicketId, ct);
    if (ticket is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Ticket not found.", ct);
      return;
    }

    var before = new { ticket.AssigneeUserId };
    ticket.AssigneeUserId = req.AssigneeUserId;
    ticket.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    await _adminService.WriteAuditAsync(actor, "support.ticket.assign", "SupportTicket", ticket.Id.ToString("D"), before, new { ticket.AssigneeUserId }, ct);
    await Send.OkAsync(ticket, ct);
  }
}

// 8) System health
public sealed class AdminSystemHealthEndpoint(AppDbContext db, ChatProviderRouter providerRouter) : EndpointWithoutRequest
{
  private readonly AppDbContext _db = db;
  private readonly ChatProviderRouter _providerRouter = providerRouter;

  public override void Configure()
  {
    Get("/admin/system/health");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var dbStatus = "up";
    try
    {
      await _db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
    }
    catch
    {
      dbStatus = "down";
    }

    var uploadsPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "uploads");
    var uploadsStatus = Directory.Exists(uploadsPath) ? "up" : "missing";

    await Send.OkAsync(new SystemHealthResponse(
      ApiStatus: "up",
      DbStatus: dbStatus,
      UploadsStatus: uploadsStatus,
      AiProviderStatus: _providerRouter.GetConfiguredProviders().Select(x => (object)x).ToList(),
      QueueHealth: new List<object>
      {
        new { queue = "question-generation", status = "running" },
        new { queue = "library-insight", status = "running" }
      },
      TraceId: HttpContext.TraceIdentifier
    ), ct);
  }
}

public sealed class AdminSystemErrorStreamEndpoint(SystemAlertHub alertHub) : EndpointWithoutRequest
{
  private readonly SystemAlertHub _alertHub = alertHub;

  public override void Configure()
  {
    Get("/admin/system/errors/stream");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    HttpContext.Response.Headers["Cache-Control"] = "no-cache";
    HttpContext.Response.Headers["Content-Type"] = "text/event-stream";
    HttpContext.Response.Headers["X-Accel-Buffering"] = "no";

    var (reader, subscription) = _alertHub.Subscribe();
    using (subscription)
    {
      await foreach (var alert in reader.ReadAllAsync(ct))
      {
        var payload = JsonSerializer.Serialize(new
        {
          alert.UserId,
          alert.Service,
          alert.Endpoint,
          alert.ErrorCode,
          alert.Message,
          alert.TraceId,
          alert.RequestId,
          alert.StatusCode,
          alert.Metadata,
          alert.CreatedAtUtc
        });

        await HttpContext.Response.WriteAsync("event: systemError\n", ct);
        await HttpContext.Response.WriteAsync($"data: {payload}\n\n", ct);
        await HttpContext.Response.Body.FlushAsync(ct);
      }
    }
  }
}

public sealed class AdminSystemUsageEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminRangeRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/system/usage");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRangeRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "system.usage", ct);
    if (actor is null) return;

    var from = req.Range?.ToLowerInvariant() switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

    var totalUsers = await _db.Users.AsNoTracking().CountAsync(x => !x.IsDeleted, ct);
    var activeUsers = await _db.ActivityLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= from, ct);
    var totalProjects = await _db.ProjectItems.AsNoTracking().CountAsync(x => !x.IsDeleted, ct);
    var totalLibraryItems = await _db.LibraryItems.AsNoTracking().CountAsync(x => !x.IsDeleted, ct);
    var totalSupportTickets = await _db.SupportTickets.AsNoTracking().CountAsync(ct);
    var aiRequests = await _db.AdaptiveProgressSignals.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= from, ct);
    var errors = await _db.SystemErrorLogs.AsNoTracking().CountAsync(x => x.LastSeenUtc >= from, ct);

    await Send.OkAsync(new
    {
      range = req.Range ?? "30d",
      totalUsers,
      activeUsers,
      totalProjects,
      totalLibraryItems,
      totalSupportTickets,
      aiRequests,
      errors,
      fromUtc = from
    }, ct);
  }
}

public sealed class AdminFeatureUsageEndpoint(AnalyticsService analyticsService, AdminPermissionService permissionService) : Endpoint<AdminRangeRequest>
{
  private readonly AnalyticsService _analyticsService = analyticsService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/system/feature-usage");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRangeRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "system.usage", ct);
    if (actor is null) return;

    var result = await _analyticsService.GetFeatureUsageMatrixAsync(req.Range, ct);
    await Send.OkAsync(result, ct);
  }
}

public sealed class AdminFeatureUsageByPlanEndpoint(AnalyticsService analyticsService, AdminPermissionService permissionService) : Endpoint<AdminRangeRequest>
{
  private readonly AnalyticsService _analyticsService = analyticsService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/system/feature-usage-by-plan");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRangeRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "system.usage", ct);
    if (actor is null) return;

    var result = await _analyticsService.GetFeatureUsageByPlanAsync(req.Range, ct);
    await Send.OkAsync(result, ct);
  }
}

public sealed class AdminFeatureHealthEndpoint(AnalyticsService analyticsService, AdminPermissionService permissionService) : Endpoint<AdminRangeRequest>
{
  private readonly AnalyticsService _analyticsService = analyticsService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/system/feature-health");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRangeRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "system.usage", ct);
    if (actor is null) return;

    var result = await _analyticsService.GetFeatureHealthAsync(req.Range, ct);
    await Send.OkAsync(result, ct);
  }
}

public sealed class AdminAuthRefreshTrendEndpoint(AppDbContext db) : Endpoint<AdminRangeRequest>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Get("/admin/system/auth-refresh-trend");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRangeRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var from = req.Range?.ToLowerInvariant() switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

    var sessions = await _db.RefreshTokenSessions.AsNoTracking().Where(x => x.CreatedAtUtc >= from).ToListAsync(ct);
    var trend = sessions
      .GroupBy(x => x.CreatedAtUtc.UtcDateTime.Date)
      .Select(g => new
      {
        date = g.Key,
        created = g.Count(),
        revoked = g.Count(x => x.RevokedAtUtc.HasValue)
      })
      .OrderBy(x => x.date)
      .ToList();

    await Send.OkAsync(new { range = req.Range ?? "30d", count = trend.Count, items = trend }, ct);
  }
}

// 9) Admin tasks
public sealed class AdminListTasksEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminTasksQuery>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/tasks");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTasksQuery req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);

    var query = _db.AdminTasks.AsNoTracking().AsQueryable();

    if (!string.IsNullOrWhiteSpace(req.Route))
    {
      var route = req.Route.Trim();
      query = query.Where(x => x.Route == route);
    }

    if (!string.IsNullOrWhiteSpace(req.Status))
    {
      var status = req.Status.Trim().ToLowerInvariant();
      query = query.Where(x => x.Status == status);
    }

    if (req.AssigneeUserId.HasValue)
    {
      var taskIds = _db.AdminTaskAssignments.AsNoTracking()
        .Where(x => x.UserId == req.AssigneeUserId.Value)
        .Select(x => x.TaskId);
      query = query.Where(x => taskIds.Contains(x.Id));
    }

    var total = await query.CountAsync(ct);
    var items = await query.OrderByDescending(x => x.UpdatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new AdminTaskDto(x.Id, x.Route, x.Title, x.Description, x.Status, x.DueAtUtc, x.LastOpenedAtUtc, x.OpenCount, x.CreatedAtUtc, x.UpdatedAtUtc))
      .ToListAsync(ct);

    await Send.OkAsync(new PagedResponse<AdminTaskDto>(items.Count, total, page, pageSize, items), ct);
  }
}

public sealed class AdminGetTaskEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminTaskByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/tasks/{taskId:guid}");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTaskByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var task = await _db.AdminTasks.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.TaskId, ct);
    if (task is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Task not found.", ct: ct);
      return;
    }

    var assignments = await _db.AdminTaskAssignments.AsNoTracking()
      .Where(x => x.TaskId == task.Id)
      .Select(x => x.UserId)
      .ToListAsync(ct);

    await Send.OkAsync(new
    {
      task = new AdminTaskDto(task.Id, task.Route, task.Title, task.Description, task.Status, task.DueAtUtc, task.LastOpenedAtUtc, task.OpenCount, task.CreatedAtUtc, task.UpdatedAtUtc),
      assignees = assignments
    }, ct);
  }
}

public sealed class AdminCreateTaskEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminCreateTaskRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/tasks");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminCreateTaskRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var task = new AdminTask
    {
      Route = req.Route.Trim(),
      Title = req.Title.Trim(),
      Description = req.Description ?? string.Empty,
      Status = req.Status?.Trim().ToLowerInvariant() ?? "open",
      DueAtUtc = req.DueAtUtc,
      CreatedByUserId = actor.UserId,
      UpdatedByUserId = actor.UserId,
      CreatedAtUtc = DateTimeOffset.UtcNow,
      UpdatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.AdminTasks.AddAsync(task, ct);
    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "admin.task.create", "AdminTask", task.Id.ToString("D"), null, new { task.Route, task.Status }, ct);

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await Send.OkAsync(new AdminTaskDto(task.Id, task.Route, task.Title, task.Description, task.Status, task.DueAtUtc, task.LastOpenedAtUtc, task.OpenCount, task.CreatedAtUtc, task.UpdatedAtUtc), ct);
  }
}

public sealed class AdminPatchTaskEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchTaskRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/tasks/{taskId:guid}");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchTaskRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var task = await _db.AdminTasks.SingleOrDefaultAsync(x => x.Id == req.TaskId, ct);
    if (task is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Task not found.", ct);
      return;
    }

    var before = new { task.Route, task.Title, task.Description, task.Status, task.DueAtUtc };

    if (req.Route is not null) task.Route = req.Route.Trim();
    if (req.Title is not null) task.Title = req.Title.Trim();
    if (req.Description is not null) task.Description = req.Description;
    if (req.Status is not null) task.Status = req.Status.Trim().ToLowerInvariant();
    if (req.DueAtUtc.HasValue) task.DueAtUtc = req.DueAtUtc;

    task.UpdatedByUserId = actor.UserId;
    task.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "admin.task.patch", "AdminTask", task.Id.ToString("D"), before, new { task.Route, task.Status, task.DueAtUtc }, ct);

    await Send.OkAsync(new AdminTaskDto(task.Id, task.Route, task.Title, task.Description, task.Status, task.DueAtUtc, task.LastOpenedAtUtc, task.OpenCount, task.CreatedAtUtc, task.UpdatedAtUtc), ct);
  }
}

public sealed class AdminDeleteTaskEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminTaskByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Delete("/admin/tasks/{taskId:guid}");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminTaskByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var task = await _db.AdminTasks.SingleOrDefaultAsync(x => x.Id == req.TaskId, ct);
    if (task is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Task not found.", ct);
      return;
    }

    await _db.AdminTaskAssignments.Where(x => x.TaskId == task.Id).ExecuteDeleteAsync(ct);
    await _db.AdminTasks.Where(x => x.Id == task.Id).ExecuteDeleteAsync(ct);
    await _adminService.WriteAuditAsync(actor, "admin.task.delete", "AdminTask", task.Id.ToString("D"), new { task.Route }, null, ct);

    await Send.OkAsync(new { taskId = task.Id, deleted = true }, ct);
  }
}

public sealed class AdminAssignTaskEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminAssignTaskRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/tasks/{taskId:guid}/assign");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAssignTaskRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var exists = await _db.AdminTaskAssignments.AnyAsync(x => x.TaskId == req.TaskId && x.UserId == req.UserId, ct);
    if (!exists)
    {
      var assignee = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.UserId && !x.IsDeleted, ct);
      if (assignee is null || !(assignee.Role.Equals("admin", StringComparison.OrdinalIgnoreCase) || assignee.Role.Equals("superadmin", StringComparison.OrdinalIgnoreCase)))
      {
        await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Assignee must be an admin or superadmin user.", ct);
        return;
      }

      await _db.AdminTaskAssignments.AddAsync(new AdminTaskAssignment { TaskId = req.TaskId, UserId = req.UserId, AssignedAtUtc = DateTimeOffset.UtcNow }, ct);
      await _db.SaveChangesAsync(ct);
      await _adminService.WriteAuditAsync(actor, "admin.task.assign", "AdminTask", req.TaskId.ToString("D"), null, new { req.UserId }, ct);
    }

    await Send.OkAsync(new { assigned = true }, ct);
  }
}

public sealed class AdminUnassignTaskEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminAssignTaskRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/tasks/{taskId:guid}/unassign");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAssignTaskRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var deleted = await _db.AdminTaskAssignments.Where(x => x.TaskId == req.TaskId && x.UserId == req.UserId).ExecuteDeleteAsync(ct);
    if (deleted > 0)
    {
      await _adminService.WriteAuditAsync(actor, "admin.task.unassign", "AdminTask", req.TaskId.ToString("D"), null, new { req.UserId }, ct);
    }

    await Send.OkAsync(new { unassigned = true }, ct);
  }
}

public sealed class AdminRouteActivityEndpoint(AppDbContext db, AdminPermissionService permissionService) : Endpoint<AdminRouteActivityRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Post("/admin/tasks/route-activity");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRouteActivityRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, "tasks.manage", ct);
    if (actor is null) return;

    var route = req.Route.Trim();
    var tasks = await _db.AdminTasks.Where(x => x.Route == route).ToListAsync(ct);
    foreach (var task in tasks)
    {
      task.LastOpenedAtUtc = DateTimeOffset.UtcNow;
      task.OpenCount += 1;
      task.UpdatedByUserId = actor.UserId;
      task.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    await _db.SaveChangesAsync(ct);
    await Send.OkAsync(new { route, updated = tasks.Count }, ct);
  }
}
public sealed class AdminSystemQueuesEndpoint : EndpointWithoutRequest
{
  public override void Configure()
  {
    Get("/admin/system/queues");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    await Send.OkAsync(new
    {
      items = new[]
      {
        new { name = "question-generation", status = "running", backlog = 0 },
        new { name = "library-insight", status = "running", backlog = 0 }
      }
    }, ct);
  }
}

public sealed class AdminSystemErrorsEndpoint(AppDbContext db) : Endpoint<AdminSystemErrorsRequest>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Get("/admin/system/errors");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminSystemErrorsRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 200);
    var from = req.Range?.ToLowerInvariant() switch
    {
      "24h" => DateTimeOffset.UtcNow.AddHours(-24),
      "7d" => DateTimeOffset.UtcNow.AddDays(-7),
      "90d" => DateTimeOffset.UtcNow.AddDays(-90),
      _ => DateTimeOffset.UtcNow.AddDays(-30)
    };

    var query = _db.SystemErrorLogs.AsNoTracking().Where(x => x.LastSeenUtc >= from);
    if (!string.IsNullOrWhiteSpace(req.Service)) query = query.Where(x => x.Service == req.Service);

    var total = await query.CountAsync(ct);
    var items = await query.OrderByDescending(x => x.LastSeenUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new
      {
        x.Id,
        x.Service,
        x.Tag,
        x.Location,
        x.Endpoint,
        x.ErrorCode,
        x.Message,
        x.Count,
        x.LastSeenUtc,
        x.TraceId,
        x.MetadataJson
      })
      .ToListAsync(ct);

    var shaped = items.Select(x => new
    {
      x.Id,
      x.Service,
      x.Tag,
      x.Location,
      x.Endpoint,
      x.ErrorCode,
      x.Message,
      x.Count,
      x.LastSeenUtc,
      x.TraceId,
      Metadata = string.IsNullOrWhiteSpace(x.MetadataJson)
        ? null
        : (object)JsonSerializer.Deserialize<JsonElement>(x.MetadataJson)
    }).Cast<object>().ToList();

    await Send.OkAsync(new PagedResponse<object>(shaped.Count, total, page, pageSize, shaped), ct);
  }
}

// 9) Audit log
public sealed class AdminAuditListEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminAuditQuery>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/audit");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAuditQuery req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.AuditRead, ct);
    if (actor is null) return;

    var result = await _adminService.QueryAuditAsync(req.Actor, req.Action, req.TargetType, req.TargetId, req.From, req.To, req.Page, req.PageSize, ct);
    if (!result.Success || result.Data is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, result.Message, ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

public sealed class AdminAuditByIdEndpoint(AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminAuditByIdRequest>
{
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/audit/{auditId:guid}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAuditByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.AuditRead, ct);
    if (actor is null) return;

    var result = await _adminService.GetAuditByIdAsync(req.AuditId, ct);
    if (!result.Success || result.Data is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync(result.Message, ct: ct);
      return;
    }

    await Send.OkAsync(result.Data, ct);
  }
}

// 10) Admin settings
public sealed class AdminGetRolesEndpoint(AppDbContext db, AdminPermissionService permissionService) : EndpointWithoutRequest
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/settings/roles");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SettingsManage, ct);
    if (actor is null) return;

    var admins = await _db.Users.AsNoTracking().Where(x => (x.Role == "admin" || x.Role == "superadmin") && !x.IsDeleted)
      .Select(x => new { x.Id, x.Email, x.DisplayName, x.Role })
      .ToListAsync(ct);

    var roleEntities = await _db.AdminRoles.AsNoTracking()
      .OrderBy(x => x.Name)
      .ToListAsync(ct);

    var roles = roleEntities.Select(AdminRoleHelpers.ToRoleDto).ToList();

    var assignments = await _db.AdminUserRoles.AsNoTracking()
      .Select(x => new { x.UserId, x.RoleId })
      .ToListAsync(ct);

    await Send.OkAsync(new { roles, admins, assignments }, ct);
  }
}

public sealed class AdminPatchRolesEndpoint(AppDbContext db, AdminService adminService) : Endpoint<AdminPatchRoleRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Patch("/admin/settings/admin-users/{adminUserId:guid}/role");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchRoleRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireSuperAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == req.AdminUserId && !x.IsDeleted, ct);
    if (user is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "User not found.", ct);
      return;
    }

    var before = new { user.Role };
    var normalized = req.Role.Trim().ToLowerInvariant();
    user.Role = normalized is "admin" or "superadmin" ? normalized : "user";
    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "settings.roles.patch", "User", user.Id.ToString("D"), before, new { user.Role }, ct);

    await Send.OkAsync(new { user.Id, user.Role }, ct);
  }
}

public sealed class AdminCreateRoleEndpoint(AppDbContext db, AdminService adminService) : Endpoint<AdminCreateRoleRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Post("/admin/settings/roles");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminCreateRoleRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireSuperAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var name = req.Name.Trim().ToLowerInvariant();
    if (await _db.AdminRoles.AnyAsync(x => x.Name == name, ct))
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Role already exists.", ct);
      return;
    }

    var role = new AdminRole
    {
      Name = name,
      Description = req.Description ?? string.Empty,
      FeatureKeysJson = JsonSerializer.Serialize(AdminRoleHelpers.NormalizeFeatures(req.Features)),
      CreatedAtUtc = DateTimeOffset.UtcNow,
      UpdatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.AdminRoles.AddAsync(role, ct);
    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "settings.role.create", "AdminRole", role.Id.ToString("D"), null, new { role.Name }, ct);

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await Send.OkAsync(AdminRoleHelpers.ToRoleDto(role), ct);
  }
}

public sealed class AdminPatchRoleDefinitionEndpoint(AppDbContext db, AdminService adminService) : Endpoint<AdminPatchRoleDefinitionRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Patch("/admin/settings/roles/{roleId:guid}");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchRoleDefinitionRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireSuperAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var role = await _db.AdminRoles.SingleOrDefaultAsync(x => x.Id == req.RoleId, ct);
    if (role is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Role not found.", ct);
      return;
    }

    var before = new { role.Name, role.Description, role.FeatureKeysJson };

    if (req.Name is not null)
    {
      role.Name = req.Name.Trim().ToLowerInvariant();
    }

    if (req.Description is not null)
    {
      role.Description = req.Description;
    }

    if (req.Features is not null)
    {
      role.FeatureKeysJson = JsonSerializer.Serialize(AdminRoleHelpers.NormalizeFeatures(req.Features));
    }

    role.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "settings.role.patch", "AdminRole", role.Id.ToString("D"), before, new { role.Name, role.Description, role.FeatureKeysJson }, ct);

    await Send.OkAsync(AdminRoleHelpers.ToRoleDto(role), ct);
  }
}

public sealed class AdminDeleteRoleEndpoint(AppDbContext db, AdminService adminService) : Endpoint<AdminRoleByIdRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Delete("/admin/settings/roles/{roleId:guid}");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminRoleByIdRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireSuperAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var role = await _db.AdminRoles.SingleOrDefaultAsync(x => x.Id == req.RoleId, ct);
    if (role is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "Role not found.", ct);
      return;
    }

    await _db.AdminUserRoles.Where(x => x.RoleId == role.Id).ExecuteDeleteAsync(ct);
    await _db.AdminRoles.Where(x => x.Id == role.Id).ExecuteDeleteAsync(ct);
    await _adminService.WriteAuditAsync(actor, "settings.role.delete", "AdminRole", role.Id.ToString("D"), new { role.Name }, null, ct);

    await Send.OkAsync(new { roleId = role.Id, deleted = true }, ct);
  }
}

public sealed class AdminAssignRoleEndpoint(AppDbContext db, AdminService adminService) : Endpoint<AdminAssignRoleRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Post("/admin/settings/roles/assign");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAssignRoleRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireSuperAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.UserId && !x.IsDeleted, ct);
    var role = await _db.AdminRoles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req.RoleId, ct);
    if (user is null || role is null)
    {
      await AdminEndpointHelpers.WriteBadRequest(HttpContext, "User or role not found.", ct);
      return;
    }

    var exists = await _db.AdminUserRoles.AnyAsync(x => x.UserId == req.UserId && x.RoleId == req.RoleId, ct);
    if (!exists)
    {
      await _db.AdminUserRoles.AddAsync(new AdminUserRole { UserId = req.UserId, RoleId = req.RoleId, CreatedAtUtc = DateTimeOffset.UtcNow }, ct);
      await _db.SaveChangesAsync(ct);
      await _adminService.WriteAuditAsync(actor, "settings.role.assign", "AdminUserRole", $"{req.UserId:D}:{req.RoleId:D}", null, new { req.UserId, req.RoleId }, ct);
    }

    await Send.OkAsync(new { assigned = true }, ct);
  }
}

public sealed class AdminUnassignRoleEndpoint(AppDbContext db, AdminService adminService) : Endpoint<AdminAssignRoleRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;

  public override void Configure()
  {
    Post("/admin/settings/roles/unassign");
    Roles("admin", "superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminAssignRoleRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireSuperAdminAsync(HttpContext, User, ct);
    if (actor is null) return;

    var deleted = await _db.AdminUserRoles.Where(x => x.UserId == req.UserId && x.RoleId == req.RoleId).ExecuteDeleteAsync(ct);
    if (deleted > 0)
    {
      await _adminService.WriteAuditAsync(actor, "settings.role.unassign", "AdminUserRole", $"{req.UserId:D}:{req.RoleId:D}", null, new { req.UserId, req.RoleId }, ct);
    }

    await Send.OkAsync(new { unassigned = true }, ct);
  }
}

public sealed class AdminGetFeatureFlagsEndpoint(AppDbContext db, AdminPermissionService permissionService) : EndpointWithoutRequest
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/settings/feature-flags");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SettingsManage, ct);
    if (actor is null) return;

    var flags = await _db.AdminFeatureFlags.AsNoTracking().OrderBy(x => x.Key)
      .Select(x => new AdminFeatureFlagDto(x.Key, x.Enabled, x.Description, x.UpdatedAtUtc))
      .ToListAsync(ct);

    await Send.OkAsync(new { count = flags.Count, items = flags }, ct);
  }
}

public sealed class AdminPatchFeatureFlagEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<AdminPatchFeatureFlagRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/settings/feature-flags/{flagKey}");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(AdminPatchFeatureFlagRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SettingsManage, ct);
    if (actor is null) return;

    var key = req.FlagKey.Trim();
    var flag = await _db.AdminFeatureFlags.SingleOrDefaultAsync(x => x.Key == key, ct);
    if (flag is null)
    {
      flag = new AdminFeatureFlag
      {
        Key = key,
        Enabled = req.Enabled,
        Description = req.Description ?? string.Empty,
        UpdatedAtUtc = DateTimeOffset.UtcNow
      };
      await _db.AdminFeatureFlags.AddAsync(flag, ct);
    }
    else
    {
      var before = new { flag.Enabled, flag.Description };
      flag.Enabled = req.Enabled;
      if (req.Description is not null) flag.Description = req.Description;
      flag.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _adminService.WriteAuditAsync(actor, "settings.feature-flag.patch", "FeatureFlag", key, before, new { flag.Enabled, flag.Description }, ct);
    }

    await _db.SaveChangesAsync(ct);
    await Send.OkAsync(new AdminFeatureFlagDto(flag.Key, flag.Enabled, flag.Description, flag.UpdatedAtUtc), ct);
  }
}

public sealed class AdminGetNotificationRoutingEndpoint(AppDbContext db, AdminPermissionService permissionService) : EndpointWithoutRequest
{
  private readonly AppDbContext _db = db;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Get("/admin/settings/notification-routing");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SettingsManage, ct);
    if (actor is null) return;

    var routing = await _db.AdminNotificationRoutings.AsNoTracking().OrderByDescending(x => x.UpdatedAtUtc).FirstOrDefaultAsync(ct);
    if (routing is null)
    {
      await Send.OkAsync(new AdminNotificationRoutingDto(string.Empty, string.Empty, string.Empty, DateTimeOffset.UtcNow), ct);
      return;
    }

    await Send.OkAsync(new AdminNotificationRoutingDto(routing.DefaultEmail, routing.EscalationEmail, routing.WebhookUrl, routing.UpdatedAtUtc), ct);
  }
}

public sealed class AdminPatchNotificationRoutingEndpoint(AppDbContext db, AdminService adminService, AdminPermissionService permissionService) : Endpoint<UpdateAdminNotificationRoutingRequest>
{
  private readonly AppDbContext _db = db;
  private readonly AdminService _adminService = adminService;
  private readonly AdminPermissionService _permissionService = permissionService;

  public override void Configure()
  {
    Patch("/admin/settings/notification-routing");
    Roles("admin","superadmin");
    Tags("Admin");
  }

  public override async Task HandleAsync(UpdateAdminNotificationRoutingRequest req, CancellationToken ct)
  {
    var actor = await AdminEndpointHelpers.RequireAdminFeatureAsync(HttpContext, User, _permissionService, AdminFeatureKeys.SettingsManage, ct);
    if (actor is null) return;

    var routing = await _db.AdminNotificationRoutings.OrderByDescending(x => x.UpdatedAtUtc).FirstOrDefaultAsync(ct);
    if (routing is null)
    {
      routing = new AdminNotificationRouting();
      await _db.AdminNotificationRoutings.AddAsync(routing, ct);
    }

    var before = new { routing.DefaultEmail, routing.EscalationEmail, routing.WebhookUrl };
    if (req.DefaultEmail is not null) routing.DefaultEmail = req.DefaultEmail.Trim();
    if (req.EscalationEmail is not null) routing.EscalationEmail = req.EscalationEmail.Trim();
    if (req.WebhookUrl is not null) routing.WebhookUrl = req.WebhookUrl.Trim();
    routing.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);
    await _adminService.WriteAuditAsync(actor, "settings.notification-routing.patch", "NotificationRouting", routing.Id.ToString("D"), before, new { routing.DefaultEmail, routing.EscalationEmail, routing.WebhookUrl }, ct);

    await Send.OkAsync(new AdminNotificationRoutingDto(routing.DefaultEmail, routing.EscalationEmail, routing.WebhookUrl, routing.UpdatedAtUtc), ct);
  }
}

// Request models
public sealed class AdminListUsersRequest
{
  public string? Search { get; init; }
  public string? Plan { get; init; }
  public string? Status { get; init; }
  public DateTimeOffset? JoinedFrom { get; init; }
  public DateTimeOffset? JoinedTo { get; init; }
  public DateTimeOffset? ActiveFrom { get; init; }
  public DateTimeOffset? ActiveTo { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
  public string? SortBy { get; init; }
  public string? SortDirection { get; init; }
}

public sealed class AdminUserByIdRequest { public Guid UserId { get; init; } }
public sealed class AdminPatchUserStatusRequest { public Guid UserId { get; init; } public bool Suspended { get; init; } }
public sealed class AdminOverviewRequest { public string? Range { get; init; } = "30d"; }
public sealed class AdminRangeRequest { public string? Range { get; init; } = "30d"; }

public sealed class AdminListProjectsRequest
{
  public string? Search { get; init; }
  public Guid? OwnerUserId { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
  public string? SortBy { get; init; }
  public string? SortDirection { get; init; }
}

public sealed class AdminProjectByIdRequest { public Guid ProjectId { get; init; } }
public sealed class AdminPatchProjectRequest { public Guid ProjectId { get; init; } public bool? Archived { get; init; } }

public sealed class AdminListLibraryItemsRequest
{
  public string? Search { get; init; }
  public string? Type { get; init; }
  public Guid? OwnerUserId { get; init; }
  public string? Status { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminLibraryByIdRequest { public Guid LibraryItemId { get; init; } }
public sealed class AdminPatchLibraryRequest { public Guid LibraryItemId { get; init; } public bool? IsDeleted { get; init; } public bool? RemoveBrokenUploadLink { get; init; } }
public sealed class AdminBulkModerationRequest { public IReadOnlyList<Guid> LibraryItemIds { get; init; } = Array.Empty<Guid>(); public bool IsDeleted { get; init; } }

public sealed class AdminAiUsageRequest
{
  public string? Range { get; init; } = "30d";
  public string? Plan { get; init; }
  public Guid? UserId { get; init; }
  public string? Endpoint { get; init; }
  public string? Tier { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminAiErrorsRequest
{
  public string? Range { get; init; } = "30d";
  public string? Endpoint { get; init; }
  public string? Tier { get; init; }
}

public sealed class AdminSubscriptionUsersRequest
{
  public string? Search { get; init; }
  public string? Plan { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminPatchSubscriptionUserRequest
{
  public Guid UserId { get; init; }
  public string? PlanCode { get; init; }
  public int? DiscountPercent { get; init; }
  public bool? UnlimitedTesting { get; init; }
}

public sealed class AdminTemporaryOverrideRequest
{
  public Guid UserId { get; init; }
  public int? DiscountPercent { get; init; }
  public bool? UnlimitedTesting { get; init; }
}

public sealed class AdminSupportTicketsQuery
{
  public string? Status { get; init; }
  public string? Priority { get; init; }
  public Guid? Assignee { get; init; }
  public Guid? UserId { get; init; }
  public string? Module { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminTicketByIdRequest { public Guid TicketId { get; init; } }

public sealed class AdminPatchSupportTicketRequest
{
  public Guid TicketId { get; init; }
  public string? Status { get; init; }
  public string? Priority { get; init; }
  public Guid? AssigneeUserId { get; init; }
  public string? ResolutionReason { get; init; }
  public DateTimeOffset? SlaTargetUtc { get; init; }
}

public sealed class AdminTicketNoteRequest
{
  public Guid TicketId { get; init; }
  public string Note { get; init; } = string.Empty;
  public bool IsInternal { get; init; } = true;
}

public sealed class AdminTicketAssignRequest
{
  public Guid TicketId { get; init; }
  public Guid AssigneeUserId { get; init; }
}

public sealed class AdminSystemErrorsRequest
{
  public string? Service { get; init; }
  public string? Range { get; init; } = "30d";
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminAuditQuery
{
  public string? Actor { get; init; }
  public string? Action { get; init; }
  public string? TargetType { get; init; }
  public string? TargetId { get; init; }
  public DateTimeOffset? From { get; init; }
  public DateTimeOffset? To { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminAuditByIdRequest { public Guid AuditId { get; init; } }
public sealed class AdminPatchRoleRequest { public Guid AdminUserId { get; init; } public string Role { get; init; } = "user"; }
public sealed class AdminPatchFeatureFlagRequest { public string FlagKey { get; init; } = string.Empty; public bool Enabled { get; init; } public string? Description { get; init; } }
public sealed class AdminCreateRoleRequest { public string Name { get; init; } = string.Empty; public string? Description { get; init; } public string[]? Features { get; init; } }
public sealed class AdminPatchRoleDefinitionRequest { public Guid RoleId { get; init; } public string? Name { get; init; } public string? Description { get; init; } public string[]? Features { get; init; } }
public sealed class AdminRoleByIdRequest { public Guid RoleId { get; init; } }
public sealed class AdminAssignRoleRequest { public Guid UserId { get; init; } public Guid RoleId { get; init; } }

public sealed class AdminTasksQuery
{
  public string? Route { get; init; }
  public string? Status { get; init; }
  public Guid? AssigneeUserId { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class AdminTaskByIdRequest { public Guid TaskId { get; init; } }
public sealed class AdminCreateTaskRequest { public string Route { get; init; } = string.Empty; public string Title { get; init; } = string.Empty; public string? Description { get; init; } public string? Status { get; init; } public DateTimeOffset? DueAtUtc { get; init; } }
public sealed class AdminPatchTaskRequest { public Guid TaskId { get; init; } public string? Route { get; init; } public string? Title { get; init; } public string? Description { get; init; } public string? Status { get; init; } public DateTimeOffset? DueAtUtc { get; init; } }
public sealed class AdminAssignTaskRequest { public Guid TaskId { get; init; } public Guid UserId { get; init; } }
public sealed class AdminRouteActivityRequest { public string Route { get; init; } = string.Empty; }

public sealed record AdminRoleDto(Guid Id, string Name, string Description, string FeatureKeysJson, string[] Features, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);
public sealed record AdminTaskDto(Guid Id, string Route, string Title, string Description, string Status, DateTimeOffset? DueAtUtc, DateTimeOffset? LastOpenedAtUtc, int OpenCount, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

internal static class AdminRoleHelpers
{
  public static AdminRoleDto ToRoleDto(AdminRole role)
  {
    var features = ParseFeatures(role.FeatureKeysJson);
    return new AdminRoleDto(role.Id, role.Name, role.Description, role.FeatureKeysJson, features, role.CreatedAtUtc, role.UpdatedAtUtc);
  }

  public static string[] ParseFeatures(string? json)
  {
    if (string.IsNullOrWhiteSpace(json))
    {
      return [];
    }

    try
    {
      return JsonSerializer.Deserialize<string[]>(json) ?? [];
    }
    catch
    {
      return [];
    }
  }

  public static string[] NormalizeFeatures(string[]? features)
  {
    if (features is null || features.Length == 0)
    {
      return [];
    }

    return features
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Select(x => x.Trim().ToLowerInvariant())
      .Distinct()
      .ToArray();
  }
}

public sealed class AdminListUsersRequestValidator : Validator<AdminListUsersRequest>
{
  public AdminListUsersRequestValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.SortDirection)
      .Must(x => string.IsNullOrWhiteSpace(x) || x.Equals("asc", StringComparison.OrdinalIgnoreCase) || x.Equals("desc", StringComparison.OrdinalIgnoreCase))
      .WithMessage("sortDirection must be 'asc' or 'desc'.");
    RuleFor(x => x.SortBy)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedSorts.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid sortBy value.");
    RuleFor(x => x.JoinedTo)
      .Must((req, to) => !to.HasValue || !req.JoinedFrom.HasValue || to.Value >= req.JoinedFrom.Value)
      .WithMessage("joinedTo must be >= joinedFrom.");
    RuleFor(x => x.ActiveTo)
      .Must((req, to) => !to.HasValue || !req.ActiveFrom.HasValue || to.Value >= req.ActiveFrom.Value)
      .WithMessage("activeTo must be >= activeFrom.");
  }

  private static readonly HashSet<string> AllowedSorts =
  [
    "createdatutc",
    "lastactiveatutc",
    "email",
    "name",
    "displayname"
  ];
}

public sealed class AdminUserByIdRequestValidator : Validator<AdminUserByIdRequest>
{
  public AdminUserByIdRequestValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
  }
}

public sealed class AdminPatchUserStatusRequestValidator : Validator<AdminPatchUserStatusRequest>
{
  public AdminPatchUserStatusRequestValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
  }
}

public sealed class AdminOverviewRequestValidator : Validator<AdminOverviewRequest>
{
  public AdminOverviewRequestValidator()
  {
    RuleFor(x => x.Range)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedRanges.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("range must be one of: 24h, 7d, 30d, 90d.");
  }

  private static readonly HashSet<string> AllowedRanges = ["24h", "7d", "30d", "90d"];
}

public sealed class AdminRangeRequestValidator : Validator<AdminRangeRequest>
{
  public AdminRangeRequestValidator()
  {
    RuleFor(x => x.Range)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedRanges.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("range must be one of: 24h, 7d, 30d, 90d.");
  }

  private static readonly HashSet<string> AllowedRanges = ["24h", "7d", "30d", "90d"];
}

public sealed class AdminListProjectsRequestValidator : Validator<AdminListProjectsRequest>
{
  public AdminListProjectsRequestValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.SortDirection)
      .Must(x => string.IsNullOrWhiteSpace(x) || x.Equals("asc", StringComparison.OrdinalIgnoreCase) || x.Equals("desc", StringComparison.OrdinalIgnoreCase))
      .WithMessage("sortDirection must be 'asc' or 'desc'.");
    RuleFor(x => x.SortBy)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedSorts.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid sortBy value.");
  }

  private static readonly HashSet<string> AllowedSorts = ["title", "createdatutc", "updatedatutc"];
}

public sealed class AdminProjectByIdRequestValidator : Validator<AdminProjectByIdRequest>
{
  public AdminProjectByIdRequestValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
  }
}

public sealed class AdminPatchProjectRequestValidator : Validator<AdminPatchProjectRequest>
{
  public AdminPatchProjectRequestValidator()
  {
    RuleFor(x => x.ProjectId).NotEmpty();
  }
}

public sealed class AdminListLibraryItemsRequestValidator : Validator<AdminListLibraryItemsRequest>
{
  public AdminListLibraryItemsRequestValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.Type)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedTypes.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("type must be one of: docs, url, note.");
    RuleFor(x => x.Status)
      .Must(x => string.IsNullOrWhiteSpace(x) || x.Equals("active", StringComparison.OrdinalIgnoreCase) || x.Equals("deleted", StringComparison.OrdinalIgnoreCase))
      .WithMessage("status must be 'active' or 'deleted'.");
  }

  private static readonly HashSet<string> AllowedTypes = ["docs", "url", "note"];
}

public sealed class AdminLibraryByIdRequestValidator : Validator<AdminLibraryByIdRequest>
{
  public AdminLibraryByIdRequestValidator()
  {
    RuleFor(x => x.LibraryItemId).NotEmpty();
  }
}

public sealed class AdminPatchLibraryRequestValidator : Validator<AdminPatchLibraryRequest>
{
  public AdminPatchLibraryRequestValidator()
  {
    RuleFor(x => x.LibraryItemId).NotEmpty();
  }
}

public sealed class AdminBulkModerationRequestValidator : Validator<AdminBulkModerationRequest>
{
  public AdminBulkModerationRequestValidator()
  {
    RuleFor(x => x.LibraryItemIds).NotEmpty();
    RuleFor(x => x.LibraryItemIds.Count).LessThanOrEqualTo(500);
  }
}

public sealed class AdminAiUsageRequestValidator : Validator<AdminAiUsageRequest>
{
  public AdminAiUsageRequestValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.Range)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedRanges.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("range must be one of: 24h, 7d, 30d, 90d.");
  }

  private static readonly HashSet<string> AllowedRanges = ["24h", "7d", "30d", "90d"];
}

public sealed class AdminAiErrorsRequestValidator : Validator<AdminAiErrorsRequest>
{
  public AdminAiErrorsRequestValidator()
  {
    RuleFor(x => x.Range)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedRanges.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("range must be one of: 24h, 7d, 30d, 90d.");
  }

  private static readonly HashSet<string> AllowedRanges = ["24h", "7d", "30d", "90d"];
}

public sealed class AdminSubscriptionUsersRequestValidator : Validator<AdminSubscriptionUsersRequest>
{
  public AdminSubscriptionUsersRequestValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
  }
}

public sealed class AdminPatchSubscriptionUserRequestValidator : Validator<AdminPatchSubscriptionUserRequest>
{
  public AdminPatchSubscriptionUserRequestValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
    RuleFor(x => x.PlanCode)
      .Must(x => string.IsNullOrWhiteSpace(x) || x is "free" or "basic" or "pro");
    RuleFor(x => x.DiscountPercent)
      .Must(x => !x.HasValue || (x.Value >= 0 && x.Value <= 100));
  }
}

public sealed class AdminTemporaryOverrideRequestValidator : Validator<AdminTemporaryOverrideRequest>
{
  public AdminTemporaryOverrideRequestValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
    RuleFor(x => x.DiscountPercent)
      .Must(x => !x.HasValue || (x.Value >= 0 && x.Value <= 100));
  }
}

public sealed class AdminSupportTicketsQueryValidator : Validator<AdminSupportTicketsQuery>
{
  public AdminSupportTicketsQueryValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.Status)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedStatuses.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid status value.");
    RuleFor(x => x.Priority)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedPriorities.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid priority value.");
    RuleFor(x => x.Module)
      .Must(x => string.IsNullOrWhiteSpace(x) || SupportCategories.Allowed.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid module value.");
  }

  private static readonly HashSet<string> AllowedStatuses = ["open", "in-progress", "resolved", "closed"];
  private static readonly HashSet<string> AllowedPriorities = ["low", "medium", "high", "urgent"];
}

public sealed class AdminTicketByIdRequestValidator : Validator<AdminTicketByIdRequest>
{
  public AdminTicketByIdRequestValidator()
  {
    RuleFor(x => x.TicketId).NotEmpty();
  }
}

public sealed class AdminPatchSupportTicketRequestValidator : Validator<AdminPatchSupportTicketRequest>
{
  public AdminPatchSupportTicketRequestValidator()
  {
    RuleFor(x => x.TicketId).NotEmpty();
    RuleFor(x => x.Status)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedStatuses.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid status value.");
    RuleFor(x => x.Priority)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedPriorities.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("Invalid priority value.");
  }

  private static readonly HashSet<string> AllowedStatuses = ["open", "in-progress", "resolved", "closed"];
  private static readonly HashSet<string> AllowedPriorities = ["low", "medium", "high", "urgent"];
}

public sealed class AdminTicketNoteRequestValidator : Validator<AdminTicketNoteRequest>
{
  public AdminTicketNoteRequestValidator()
  {
    RuleFor(x => x.TicketId).NotEmpty();
    RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
  }
}

public sealed class AdminTicketAssignRequestValidator : Validator<AdminTicketAssignRequest>
{
  public AdminTicketAssignRequestValidator()
  {
    RuleFor(x => x.TicketId).NotEmpty();
    RuleFor(x => x.AssigneeUserId).NotEmpty();
  }
}

public sealed class AdminSystemErrorsRequestValidator : Validator<AdminSystemErrorsRequest>
{
  public AdminSystemErrorsRequestValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.Range)
      .Must(x => string.IsNullOrWhiteSpace(x) || AllowedRanges.Contains(x.Trim().ToLowerInvariant()))
      .WithMessage("range must be one of: 24h, 7d, 30d, 90d.");
  }

  private static readonly HashSet<string> AllowedRanges = ["24h", "7d", "30d", "90d"];
}

public sealed class AdminAuditQueryValidator : Validator<AdminAuditQuery>
{
  public AdminAuditQueryValidator()
  {
    RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    RuleFor(x => x.To)
      .Must((req, to) => !to.HasValue || !req.From.HasValue || to.Value >= req.From.Value)
      .WithMessage("to must be >= from.");
  }
}

public sealed class AdminAuditByIdRequestValidator : Validator<AdminAuditByIdRequest>
{
  public AdminAuditByIdRequestValidator()
  {
    RuleFor(x => x.AuditId).NotEmpty();
  }
}

public sealed class AdminPatchRoleRequestValidator : Validator<AdminPatchRoleRequest>
{
  public AdminPatchRoleRequestValidator()
  {
    RuleFor(x => x.AdminUserId).NotEmpty();
    RuleFor(x => x.Role)
      .NotEmpty()
      .Must(x => x.Equals("admin", StringComparison.OrdinalIgnoreCase) || x.Equals("user", StringComparison.OrdinalIgnoreCase) || x.Equals("superadmin", StringComparison.OrdinalIgnoreCase))
      .WithMessage("role must be 'admin', 'superadmin', or 'user'.");
  }
}

public sealed class AdminCreateRoleRequestValidator : Validator<AdminCreateRoleRequest>
{
  public AdminCreateRoleRequestValidator()
  {
    RuleFor(x => x.Name).NotEmpty().MaximumLength(64);
    RuleFor(x => x.Description).MaximumLength(400);

    When(x => x.Features is not null, () =>
    {
      RuleForEach(x => x.Features!)
        .Must(Core.Infrastructure.Admin.AdminFeatureKeys.IsValid)
        .WithMessage("Unknown feature key.");
    });
  }
}

public sealed class AdminPatchRoleDefinitionRequestValidator : Validator<AdminPatchRoleDefinitionRequest>
{
  public AdminPatchRoleDefinitionRequestValidator()
  {
    RuleFor(x => x.RoleId).NotEmpty();
    RuleFor(x => x.Name).MaximumLength(64);
    RuleFor(x => x.Description).MaximumLength(400);

    When(x => x.Features is not null, () =>
    {
      RuleForEach(x => x.Features!)
        .Must(Core.Infrastructure.Admin.AdminFeatureKeys.IsValid)
        .WithMessage("Unknown feature key.");
    });
  }
}

public sealed class AdminRoleByIdRequestValidator : Validator<AdminRoleByIdRequest>
{
  public AdminRoleByIdRequestValidator()
  {
    RuleFor(x => x.RoleId).NotEmpty();
  }
}

public sealed class AdminAssignRoleRequestValidator : Validator<AdminAssignRoleRequest>
{
  public AdminAssignRoleRequestValidator()
  {
    RuleFor(x => x.UserId).NotEmpty();
    RuleFor(x => x.RoleId).NotEmpty();
  }
}

public sealed class AdminTasksQueryValidator : Validator<AdminTasksQuery>
{
  public AdminTasksQueryValidator()
  {
    RuleFor(x => x.Page).GreaterThan(0);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    When(x => x.Status is not null, () =>
    {
      RuleFor(x => x.Status!)
        .Must(x => x.Trim().ToLowerInvariant() is "open" or "in-progress" or "done")
        .WithMessage("status must be open|in-progress|done.");
    });
  }
}

public sealed class AdminCreateTaskRequestValidator : Validator<AdminCreateTaskRequest>
{
  public AdminCreateTaskRequestValidator()
  {
    RuleFor(x => x.Route).NotEmpty().MaximumLength(256);
    RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
    RuleFor(x => x.Description).MaximumLength(2000);
    When(x => x.Status is not null, () =>
    {
      RuleFor(x => x.Status!)
        .Must(x => x.Trim().ToLowerInvariant() is "open" or "in-progress" or "done")
        .WithMessage("status must be open|in-progress|done.");
    });
  }
}

public sealed class AdminPatchTaskRequestValidator : Validator<AdminPatchTaskRequest>
{
  public AdminPatchTaskRequestValidator()
  {
    RuleFor(x => x.TaskId).NotEmpty();
    RuleFor(x => x.Route).MaximumLength(256);
    RuleFor(x => x.Title).MaximumLength(200);
    RuleFor(x => x.Description).MaximumLength(2000);
    When(x => x.Status is not null, () =>
    {
      RuleFor(x => x.Status!)
        .Must(x => x.Trim().ToLowerInvariant() is "open" or "in-progress" or "done")
        .WithMessage("status must be open|in-progress|done.");
    });
  }
}

public sealed class AdminTaskByIdRequestValidator : Validator<AdminTaskByIdRequest>
{
  public AdminTaskByIdRequestValidator()
  {
    RuleFor(x => x.TaskId).NotEmpty();
  }
}

public sealed class AdminAssignTaskRequestValidator : Validator<AdminAssignTaskRequest>
{
  public AdminAssignTaskRequestValidator()
  {
    RuleFor(x => x.TaskId).NotEmpty();
    RuleFor(x => x.UserId).NotEmpty();
  }
}

public sealed class AdminRouteActivityRequestValidator : Validator<AdminRouteActivityRequest>
{
  public AdminRouteActivityRequestValidator()
  {
    RuleFor(x => x.Route).NotEmpty().MaximumLength(256);
  }
}

public sealed class AdminPatchFeatureFlagRequestValidator : Validator<AdminPatchFeatureFlagRequest>
{
  public AdminPatchFeatureFlagRequestValidator()
  {
    RuleFor(x => x.FlagKey).NotEmpty().MaximumLength(128);
    RuleFor(x => x.Description).MaximumLength(400);
  }
}
