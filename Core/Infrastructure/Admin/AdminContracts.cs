namespace Core.Infrastructure.Admin;

public sealed record PagedResponse<T>(
  int Count,
  int TotalCount,
  int Page,
  int PageSize,
  IReadOnlyList<T> Items
);

public sealed record AdminResult<T>(
  bool Success,
  string Message,
  T? Data = default
);

public sealed record AdminUserListItem(
  Guid Id,
  string Email,
  string Name,
  string DisplayName,
  DateTimeOffset CreatedAtUtc,
  DateTimeOffset? LastActiveAtUtc,
  string Role,
  string PlanCode,
  string Status,
  bool IsLocked,
  bool IsDeleted
);

public sealed record AdminUserDetail(
  AdminUserListItem User,
  object Subscription,
  object EffectiveLimits,
  object ProjectSummary,
  object LibrarySummary,
  IReadOnlyList<object> RecentAiUsageErrors,
  IReadOnlyList<object> AuditTrail
);

public sealed record AdminOverviewResponse(
  string Range,
  int Dau,
  int Wau,
  int Mau,
  int NewSignups,
  int ActiveProjects,
  int GeneratedQuestions,
  int ChatRequests,
  double ErrorRate,
  IReadOnlyList<object> UsageByPlan,
  IReadOnlyList<string> TopWarningBanners,
  IReadOnlyList<object> RecentAdminActions
);

public sealed record AdminModerationUpdateRequest(
  bool? IsDeleted = null,
  string? ModerationStatus = null,
  bool? RemoveBrokenUploadLink = null
);

public sealed record AdminUserStatusPatchRequest(
  bool Suspended
);

public sealed record AdminSubscriptionPatchRequest(
  string? PlanCode = null,
  int? DiscountPercent = null,
  bool? UnlimitedTesting = null
);

public sealed record SupportTicketDto(
  Guid Id,
  Guid OwnerUserId,
  Guid? AssigneeUserId,
  string Title,
  string Description,
  string Module,
  string Priority,
  string Status,
  DateTimeOffset? SlaTargetUtc,
  bool SlaBreached,
  string ResolutionReason,
  DateTimeOffset CreatedAtUtc,
  DateTimeOffset UpdatedAtUtc
);

public sealed record SupportTicketNoteDto(
  Guid Id,
  Guid TicketId,
  Guid AuthorUserId,
  string Note,
  bool IsInternal,
  DateTimeOffset CreatedAtUtc
);

public sealed record CreateSupportTicketRequest(
  Guid UserId,
  string Title,
  string Description,
  string Module,
  string Priority,
  DateTimeOffset? SlaTargetUtc
);

public sealed record UpdateSupportTicketRequest(
  string? Status = null,
  string? Priority = null,
  Guid? AssigneeUserId = null,
  string? ResolutionReason = null,
  DateTimeOffset? SlaTargetUtc = null
);

public sealed record AddSupportTicketNoteRequest(
  string Note,
  bool IsInternal = true
);

public sealed record AssignSupportTicketRequest(
  Guid AssigneeUserId
);

public sealed record AdminFeatureFlagDto(
  string Key,
  bool Enabled,
  string Description,
  DateTimeOffset UpdatedAtUtc
);

public sealed record AdminNotificationRoutingDto(
  string DefaultEmail,
  string EscalationEmail,
  string WebhookUrl,
  DateTimeOffset UpdatedAtUtc
);

public sealed record UpdateAdminNotificationRoutingRequest(
  string? DefaultEmail = null,
  string? EscalationEmail = null,
  string? WebhookUrl = null
);

public sealed record SystemHealthResponse(
  string ApiStatus,
  string DbStatus,
  string UploadsStatus,
  IReadOnlyList<object> AiProviderStatus,
  IReadOnlyList<object> QueueHealth,
  string TraceId
);
