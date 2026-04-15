using System.Text.Json;
using Core.Domain.Entities;
using Core.Domain.Entities.Admin;
using Core.Domain.Entities.Subscriptions;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Admin;

public sealed class AdminService(
  AppDbContext db,
  IHttpContextAccessor httpContextAccessor,
  SubscriptionService subscriptionService,
  ILogger<AdminService> logger)
{
  private readonly AppDbContext _db = db;
  private readonly IHttpContextAccessor _httpContextAccessor = httpContextAccessor;
  private readonly SubscriptionService _subscriptionService = subscriptionService;
  private readonly ILogger<AdminService> _logger = logger;

  public async Task<AdminResult<PagedResponse<AdminUserListItem>>> ListUsersAsync(
    string? search,
    string? plan,
    string? status,
    DateTimeOffset? joinedFrom,
    DateTimeOffset? joinedTo,
    DateTimeOffset? activeFrom,
    DateTimeOffset? activeTo,
    int page,
    int pageSize,
    string? sortBy,
    string? sortDirection,
    CancellationToken ct = default)
  {
    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize, 1, 200);

    var usersQuery = _db.Users.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(search))
    {
      var term = $"%{search.Trim()}%";
      usersQuery = usersQuery.Where(x =>
        EF.Functions.ILike(x.Email, term) ||
        EF.Functions.ILike(x.Name, term) ||
        EF.Functions.ILike(x.DisplayName, term));
    }

    if (joinedFrom.HasValue)
    {
      usersQuery = usersQuery.Where(x => x.CreatedAtUtc >= joinedFrom.Value);
    }

    if (joinedTo.HasValue)
    {
      usersQuery = usersQuery.Where(x => x.CreatedAtUtc <= joinedTo.Value);
    }

    if (!string.IsNullOrWhiteSpace(status))
    {
      var normalized = status.Trim().ToLowerInvariant();
      usersQuery = normalized switch
      {
        "deleted" => usersQuery.Where(x => x.IsDeleted),
        "suspended" => usersQuery.Where(x => !x.IsDeleted && x.IsSuspended),
        "active" => usersQuery.Where(x => !x.IsDeleted && !x.IsSuspended),
        _ => usersQuery
      };
    }

    var query = usersQuery.Select(u => new
    {
      User = u,
      PlanCode = _db.UserSubscriptions
        .Where(s => s.UserId == u.Id)
        .Select(s => s.PlanCode)
        .FirstOrDefault() ?? "free",
      LastActiveAtUtc = _db.ActivityLogs
        .Where(a => a.OwnerUserId == u.Id)
        .Select(a => (DateTimeOffset?)a.CreatedAtUtc)
        .Max()
    });

    if (!string.IsNullOrWhiteSpace(plan))
    {
      var normalized = plan.Trim().ToLowerInvariant();
      query = query.Where(x => x.PlanCode.ToLower() == normalized);
    }

    if (activeFrom.HasValue)
    {
      query = query.Where(x => x.LastActiveAtUtc.HasValue && x.LastActiveAtUtc.Value >= activeFrom.Value);
    }

    if (activeTo.HasValue)
    {
      query = query.Where(x => x.LastActiveAtUtc.HasValue && x.LastActiveAtUtc.Value <= activeTo.Value);
    }

    query = (sortBy?.Trim().ToLowerInvariant(), sortDirection?.Trim().ToLowerInvariant()) switch
    {
      ("email", "asc") => query.OrderBy(x => x.User.Email),
      ("email", "desc") => query.OrderByDescending(x => x.User.Email),
      ("name", "asc") => query.OrderBy(x => x.User.Name),
      ("name", "desc") => query.OrderByDescending(x => x.User.Name),
      ("displayname", "asc") => query.OrderBy(x => x.User.DisplayName),
      ("displayname", "desc") => query.OrderByDescending(x => x.User.DisplayName),
      ("lastactiveatutc", "asc") => query.OrderBy(x => x.LastActiveAtUtc ?? DateTimeOffset.MaxValue),
      ("lastactiveatutc", "desc") => query.OrderByDescending(x => x.LastActiveAtUtc ?? DateTimeOffset.MinValue),
      ("createdatutc", "asc") => query.OrderBy(x => x.User.CreatedAtUtc),
      ("createdatutc", "desc") => query.OrderByDescending(x => x.User.CreatedAtUtc),
      _ => query.OrderByDescending(x => x.User.CreatedAtUtc)
    };

    var total = await query.CountAsync(ct);
    var items = await query
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new AdminUserListItem(
        x.User.Id,
        x.User.Email,
        x.User.Name,
        x.User.DisplayName,
        x.User.CreatedAtUtc,
        x.LastActiveAtUtc,
        x.User.Role,
        x.PlanCode,
        x.User.IsDeleted ? "deleted" : x.User.IsSuspended ? "suspended" : "active",
        x.User.IsLocked,
        x.User.IsDeleted))
      .ToListAsync(ct);

    return Ok(new PagedResponse<AdminUserListItem>(items.Count, total, page, pageSize, items));
  }

  public async Task<AdminResult<AdminUserDetail>> GetUserDetailAsync(Guid userId, CancellationToken ct = default)
  {
    var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
    if (user is null)
    {
      return Fail<AdminUserDetail>("User not found.");
    }

    await _subscriptionService.EnsureFreeSubscriptionAsync(userId, ct);
    var subscription = await _db.UserSubscriptions.AsNoTracking().SingleAsync(x => x.UserId == userId, ct);
    var plan = await _db.SubscriptionPlans.AsNoTracking().SingleAsync(x => x.Code == subscription.PlanCode, ct);
    var now = DateTimeOffset.UtcNow;
    var usage = await BuildUsageMetersAsync(userId, subscription.CurrentPeriodStartUtc, subscription.CurrentPeriodEndUtc, ct);

    var projectSummary = new
    {
      totalProjects = await _db.ProjectItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted, ct),
      activeProjects = await _db.ProjectItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted && (x.End == null || x.End >= now), ct)
    };

    var librarySummary = new
    {
      totalLibraryItems = await _db.LibraryItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted, ct),
      notes = await _db.LibraryItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted && x.LibraryItemType == LibraryItemType.Note, ct),
      docs = await _db.LibraryItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted && x.LibraryItemType == LibraryItemType.Docs, ct),
      urls = await _db.LibraryItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted && x.LibraryItemType == LibraryItemType.Url, ct)
    };

    var aiUsage = await _db.AdaptiveProgressSignals
      .AsNoTracking()
      .Where(x => x.OwnerUserId == userId)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Take(20)
      .Select(x => (object)new
      {
        x.Id,
        source = x.Source.ToString(),
        x.MetadataJson,
        x.CreatedAtUtc
      })
      .ToListAsync(ct);

    var audit = await _db.AdminAuditLogs
      .AsNoTracking()
      .Where(x => x.TargetId == userId.ToString("D") || x.ActorUserId == userId)
      .OrderByDescending(x => x.TimestampUtc)
      .Take(50)
      .Select(x => (object)new
      {
        x.Id,
        x.Action,
        x.TargetType,
        x.TargetId,
        x.ActorDisplayName,
        x.TimestampUtc
      })
      .ToListAsync(ct);

    var detail = new AdminUserDetail(
      User: new AdminUserListItem(
        user.Id,
        user.Email,
        user.Name,
        user.DisplayName,
        user.CreatedAtUtc,
        await _db.ActivityLogs.AsNoTracking().Where(x => x.OwnerUserId == userId).MaxAsync(x => (DateTimeOffset?)x.CreatedAtUtc, ct),
        user.Role,
        plan.Code,
        user.IsDeleted ? "deleted" : user.IsSuspended ? "suspended" : "active",
        user.IsLocked,
        user.IsDeleted),
      Subscription: new
      {
        planCode = plan.Code,
        planName = plan.Name,
        subscription.CurrentPeriodStartUtc,
        subscription.CurrentPeriodEndUtc,
        subscription.DiscountPercent,
        unlimitedTesting = subscription.IsTestingOverride
      },
      EffectiveLimits: new
      {
        plan.MonthlyQuestionLimit,
        plan.MonthlyEssayLimit,
        plan.DocumentLimit,
        plan.MonthlyProcessedPageLimit,
        usage
      },
      ProjectSummary: projectSummary,
      LibrarySummary: librarySummary,
      RecentAiUsageErrors: aiUsage,
      AuditTrail: audit);

    return Ok(detail);
  }

  public async Task<AdminResult<bool>> SetUserSuspendedAsync(CurrentUser actor, Guid userId, bool suspended, CancellationToken ct = default)
  {
    var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
    if (user is null)
    {
      return Fail<bool>("User not found.");
    }

    var before = new { user.IsSuspended, user.IsLocked, user.IsDeleted };
    user.IsSuspended = suspended;
    if (suspended)
    {
      user.IsLocked = true;
    }
    else
    {
      user.IsLocked = false;
      user.FailedLoginAttempts = 0;
    }

    await _db.SaveChangesAsync(ct);
    await WriteAuditAsync(actor, "user.status.patch", "User", userId.ToString("D"), before, new { user.IsSuspended, user.IsLocked, user.IsDeleted }, ct);
    return Ok(true, suspended ? "User suspended." : "User unsuspended.");
  }

  public async Task<AdminResult<bool>> ResetUserSessionsAsync(CurrentUser actor, Guid userId, CancellationToken ct = default)
  {
    var sessions = await _db.RefreshTokenSessions.Where(x => x.UserId == userId && x.RevokedAtUtc == null).ToListAsync(ct);
    foreach (var session in sessions)
    {
      session.RevokedAtUtc = DateTimeOffset.UtcNow;
    }

    await _db.SaveChangesAsync(ct);
    await WriteAuditAsync(actor, "user.sessions.reset", "User", userId.ToString("D"), new { activeSessions = sessions.Count }, new { activeSessions = 0 }, ct);
    return Ok(true);
  }

  public async Task<AdminResult<bool>> ForceLogoutUserAsync(CurrentUser actor, Guid userId, CancellationToken ct = default)
    => await ResetUserSessionsAsync(actor, userId, ct);

  public async Task<AdminResult<bool>> UnlockUserAsync(CurrentUser actor, Guid userId, CancellationToken ct = default)
  {
    var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
    if (user is null)
    {
      return Fail<bool>("User not found.");
    }

    var before = new { user.IsLocked, user.FailedLoginAttempts };
    user.IsLocked = false;
    user.FailedLoginAttempts = 0;
    await _db.SaveChangesAsync(ct);
    await WriteAuditAsync(actor, "user.unlock", "User", userId.ToString("D"), before, new { user.IsLocked, user.FailedLoginAttempts }, ct);
    return Ok(true, "User unlocked.");
  }

  public async Task<AdminResult<object>> GetUserUsageAsync(Guid userId, CancellationToken ct = default)
  {
    var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct);
    if (user is null)
    {
      return Fail<object>("User not found.");
    }

    await _subscriptionService.EnsureFreeSubscriptionAsync(userId, ct);
    var subscription = await _db.UserSubscriptions.AsNoTracking().SingleAsync(x => x.UserId == userId, ct);
    var plan = await _db.SubscriptionPlans.AsNoTracking().SingleAsync(x => x.Code == subscription.PlanCode, ct);
    var usage = await BuildUsageMetersAsync(userId, subscription.CurrentPeriodStartUtc, subscription.CurrentPeriodEndUtc, ct);

    return Ok<object>(new
    {
      userId,
      planCode = plan.Code,
      planName = plan.Name,
      limits = new
      {
        plan.MonthlyQuestionLimit,
        plan.MonthlyEssayLimit,
        plan.DocumentLimit,
        plan.MonthlyProcessedPageLimit
      },
      usage,
      subscription.CurrentPeriodStartUtc,
      subscription.CurrentPeriodEndUtc
    });
  }

  public async Task<AdminResult<IReadOnlyList<object>>> GetUserAuditAsync(Guid userId, CancellationToken ct = default)
  {
    var items = await _db.AdminAuditLogs.AsNoTracking()
      .Where(x => x.ActorUserId == userId || x.TargetId == userId.ToString("D"))
      .OrderByDescending(x => x.TimestampUtc)
      .Take(200)
      .Select(x => (object)new
      {
        x.Id,
        x.Action,
        x.TargetType,
        x.TargetId,
        x.BeforeSummary,
        x.AfterSummary,
        x.RequestId,
        x.TimestampUtc
      })
      .ToListAsync(ct);
    return Ok<IReadOnlyList<object>>(items);
  }

  public async Task<AdminResult<AdminOverviewResponse>> GetOverviewAsync(string range, CancellationToken ct = default)
  {
    var now = DateTimeOffset.UtcNow;
    var from = RangeToFrom(range, now);

    var dau = await _db.ActivityLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= now.AddDays(-1)).Select(x => x.OwnerUserId).Distinct().CountAsync(ct);
    var wau = await _db.ActivityLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= now.AddDays(-7)).Select(x => x.OwnerUserId).Distinct().CountAsync(ct);
    var mau = await _db.ActivityLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= now.AddDays(-30)).Select(x => x.OwnerUserId).Distinct().CountAsync(ct);
    var signups = await _db.Users.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= from, ct);
    var activeProjects = await _db.ProjectItems.AsNoTracking().CountAsync(x => !x.IsDeleted && x.UpdatedAtUtc >= from, ct);
    var generatedQuestions = await _db.ActivityLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= from && x.ActivityType == "question_generated", ct);
    var chatRequests = await _db.AdaptiveProgressSignals.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= from && x.Source == Domain.Entities.Adaptive.AdaptiveSignalSource.ChatInteraction, ct);

    var totalRequests = await _db.ActivityLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= from, ct);
    var totalErrors = await _db.SystemErrorLogs.AsNoTracking().CountAsync(x => x.LastSeenUtc >= from, ct);
    var errorRate = totalRequests == 0 ? 0 : Math.Round((double)totalErrors / totalRequests, 4);

    var usageByPlan = await _db.UserSubscriptions.AsNoTracking()
      .GroupBy(x => x.PlanCode)
      .Select(g => (object)new
      {
        planCode = g.Key,
        users = g.Count()
      })
      .ToListAsync(ct);

    var warnings = await _db.SystemErrorLogs.AsNoTracking()
      .Where(x => x.LastSeenUtc >= from)
      .OrderByDescending(x => x.Count)
      .Take(5)
      .Select(x => $"{x.Service}:{x.ErrorCode} ({x.Count})")
      .ToListAsync(ct);

    var recentAdminActions = await _db.AdminAuditLogs.AsNoTracking()
      .OrderByDescending(x => x.TimestampUtc)
      .Take(20)
      .Select(x => (object)new
      {
        x.Id,
        x.ActorDisplayName,
        x.Action,
        x.TargetType,
        x.TimestampUtc
      })
      .ToListAsync(ct);

    return Ok(new AdminOverviewResponse(
      range,
      dau,
      wau,
      mau,
      signups,
      activeProjects,
      generatedQuestions,
      chatRequests,
      errorRate,
      usageByPlan,
      warnings,
      recentAdminActions));
  }

  public async Task LogSystemErrorAsync(
    Guid? userId,
    string service,
    string endpoint,
    string errorCode,
    string message,
    string traceId,
    object? metadata = null,
    CancellationToken ct = default)
  {
    try
    {
      var tag = InferTag(endpoint, errorCode);
      var location = InferLocation(endpoint);
      var safeMessage = SanitizeMessage(message);

      var existing = await _db.SystemErrorLogs
        .Where(x => x.Service == service && x.Endpoint == endpoint && x.ErrorCode == errorCode && x.Message == safeMessage)
        .OrderByDescending(x => x.LastSeenUtc)
        .FirstOrDefaultAsync(ct);

      if (existing is not null && existing.LastSeenUtc >= DateTimeOffset.UtcNow.AddHours(-2))
      {
        existing.Count++;
        existing.LastSeenUtc = DateTimeOffset.UtcNow;
        existing.TraceId = traceId;
        await _db.SaveChangesAsync(ct);
        return;
      }

      await _db.SystemErrorLogs.AddAsync(new SystemErrorLog
      {
        UserId = userId,
        Service = service,
        Endpoint = endpoint,
        ErrorCode = errorCode,
        Message = safeMessage,
        Tag = tag,
        Location = location,
        TraceId = traceId,
        MetadataJson = metadata is null ? string.Empty : JsonSerializer.Serialize(metadata),
        LastSeenUtc = DateTimeOffset.UtcNow,
        CreatedAtUtc = DateTimeOffset.UtcNow
      }, ct);
      await _db.SaveChangesAsync(ct);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed writing system error log");
    }
  }

  private static string InferTag(string endpoint, string errorCode)
  {
    var path = endpoint.ToLowerInvariant();
    if (path.Contains("/ai") || path.Contains("/adaptive")) return "ai";
    if (path.Contains("/auth") || path.Contains("auth")) return "auth";
    if (path.Contains("/library")) return "library";
    if (path.Contains("/projects") || path.Contains("/project")) return "project";
    if (path.Contains("/feedback") || path.Contains("/support")) return "support";
    if (errorCode.StartsWith("Http5", StringComparison.OrdinalIgnoreCase)) return "system";
    return "system";
  }

  private static string InferLocation(string endpoint)
  {
    var path = endpoint.ToLowerInvariant();
    if (path.Contains("/admin")) return "admin";
    if (path.Contains("/auth")) return "auth";
    if (path.Contains("/library")) return "library";
    if (path.Contains("/projects") || path.Contains("/project")) return "project";
    if (path.Contains("/ai") || path.Contains("/adaptive")) return "ai";
    return "api";
  }

  private static string SanitizeMessage(string message)
  {
    if (string.IsNullOrWhiteSpace(message))
    {
      return "Unknown error";
    }

    var trimmed = message.Trim();
    if (trimmed.Length > 500)
    {
      trimmed = trimmed[..500];
    }

    return trimmed;
  }

  public async Task WriteAuditAsync(CurrentUser actor, string action, string targetType, string targetId, object? before, object? after, CancellationToken ct = default)
  {
    var actorUser = await _db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == actor.UserId, ct);
    var http = _httpContextAccessor.HttpContext;
    var requestId = http?.TraceIdentifier ?? string.Empty;
    var ip = http?.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
    var userAgent = http?.Request.Headers.UserAgent.ToString() ?? string.Empty;

    await _db.AdminAuditLogs.AddAsync(new AdminAuditLog
    {
      ActorUserId = actor.UserId,
      ActorEmail = actorUser?.Email ?? actor.Email,
      ActorDisplayName = actorUser?.DisplayName ?? actor.Email,
      Action = action,
      TargetType = targetType,
      TargetId = targetId,
      BeforeSummary = before is null ? string.Empty : JsonSerializer.Serialize(before),
      AfterSummary = after is null ? string.Empty : JsonSerializer.Serialize(after),
      RequestId = requestId,
      IpAddress = ip,
      UserAgent = userAgent,
      TimestampUtc = DateTimeOffset.UtcNow
    }, ct);
    await _db.SaveChangesAsync(ct);
  }

  public async Task<AdminResult<PagedResponse<object>>> QueryAuditAsync(
    string? actor,
    string? action,
    string? targetType,
    string? targetId,
    DateTimeOffset? from,
    DateTimeOffset? to,
    int page,
    int pageSize,
    CancellationToken ct = default)
  {
    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize, 1, 200);
    var query = _db.AdminAuditLogs.AsNoTracking().AsQueryable();

    if (!string.IsNullOrWhiteSpace(actor))
    {
      var term = actor.Trim().ToLowerInvariant();
      query = query.Where(x => x.ActorEmail.ToLower().Contains(term) || x.ActorDisplayName.ToLower().Contains(term));
    }

    if (!string.IsNullOrWhiteSpace(action))
    {
      query = query.Where(x => x.Action == action);
    }

    if (!string.IsNullOrWhiteSpace(targetType))
    {
      query = query.Where(x => x.TargetType == targetType);
    }

    if (!string.IsNullOrWhiteSpace(targetId))
    {
      query = query.Where(x => x.TargetId == targetId);
    }

    if (from.HasValue)
    {
      query = query.Where(x => x.TimestampUtc >= from.Value);
    }

    if (to.HasValue)
    {
      query = query.Where(x => x.TimestampUtc <= to.Value);
    }

    var total = await query.CountAsync(ct);
    var items = await query.OrderByDescending(x => x.TimestampUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => (object)new
      {
        x.Id,
        x.ActorUserId,
        x.ActorEmail,
        x.ActorDisplayName,
        x.Action,
        x.TargetType,
        x.TargetId,
        x.BeforeSummary,
        x.AfterSummary,
        x.RequestId,
        x.TimestampUtc,
        x.IpAddress,
        x.UserAgent
      })
      .ToListAsync(ct);

    return Ok(new PagedResponse<object>(items.Count, total, page, pageSize, items));
  }

  public async Task<AdminResult<object>> GetAuditByIdAsync(Guid auditId, CancellationToken ct = default)
  {
    var item = await _db.AdminAuditLogs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == auditId, ct);
    if (item is null)
    {
      return Fail<object>("Audit log not found.");
    }

    return Ok<object>(new
    {
      item.Id,
      item.ActorUserId,
      item.ActorEmail,
      item.ActorDisplayName,
      item.Action,
      item.TargetType,
      item.TargetId,
      item.BeforeSummary,
      item.AfterSummary,
      item.RequestId,
      item.TimestampUtc,
      item.IpAddress,
      item.UserAgent
    });
  }

  private async Task<object> BuildUsageMetersAsync(Guid userId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
  {
    var questions = await _db.ActivityLogs.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && x.ActivityType == "question_generated" && x.CreatedAtUtc >= start && x.CreatedAtUtc < end, ct);
    var essays = await _db.ActivityLogs.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && x.ActivityType == "essay_checked" && x.CreatedAtUtc >= start && x.CreatedAtUtc < end, ct);
    var docs = await _db.LibraryItems.AsNoTracking().CountAsync(x => x.OwnerUserId == userId && !x.IsDeleted && x.LibraryItemType == LibraryItemType.Docs, ct);
    var pages = await _db.LibraryItems.AsNoTracking().Where(x => x.OwnerUserId == userId && !x.IsDeleted).SumAsync(x => x.ProcessedPageCount, ct);
    return new
    {
      usedQuestions = questions,
      usedEssayGradings = essays,
      usedDocuments = docs,
      usedProcessedPages = pages
    };
  }

  private static List<AdminUserListItem> ApplyUserSort(List<AdminUserListItem> list, string? sortBy, string? sortDirection)
  {
    var desc = string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase);
    var key = sortBy?.Trim().ToLowerInvariant() ?? "createdatutc";
    return (key, desc) switch
    {
      ("email", true) => list.OrderByDescending(x => x.Email).ToList(),
      ("email", false) => list.OrderBy(x => x.Email).ToList(),
      ("lastactiveatutc", true) => list.OrderByDescending(x => x.LastActiveAtUtc).ToList(),
      ("lastactiveatutc", false) => list.OrderBy(x => x.LastActiveAtUtc).ToList(),
      ("name", true) => list.OrderByDescending(x => x.Name).ToList(),
      ("name", false) => list.OrderBy(x => x.Name).ToList(),
      ("createdatutc", false) => list.OrderBy(x => x.CreatedAtUtc).ToList(),
      _ => list.OrderByDescending(x => x.CreatedAtUtc).ToList()
    };
  }

  private static DateTimeOffset RangeToFrom(string range, DateTimeOffset now) => range switch
  {
    "24h" => now.AddHours(-24),
    "7d" => now.AddDays(-7),
    "90d" => now.AddDays(-90),
    _ => now.AddDays(-30)
  };

  private static AdminResult<T> Ok<T>(T data, string message = "OK")
    => new(true, message, data);

  private static AdminResult<T> Fail<T>(string message)
    => new(false, message, default);
}
