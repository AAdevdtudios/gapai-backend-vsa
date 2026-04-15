namespace Core.Infrastructure.Admin;

using System.Collections.Generic;

public static class AdminFeatureKeys
{
  public const string UsersManage = "users.manage";
  public const string ContentModeration = "content.moderation";
  public const string FeedbackManage = "feedback.manage";
  public const string SupportManage = "support.manage";
  public const string BillingManage = "billing.manage";
  public const string AiTelemetry = "ai.telemetry";
  public const string AuditRead = "audit.read";
  public const string SettingsManage = "settings.manage";
  public const string TasksManage = "tasks.manage";
  public const string SystemUsage = "system.usage";

  // Used for strict validation of admin role feature keys.
  public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
  {
    UsersManage,
    ContentModeration,
    FeedbackManage,
    SupportManage,
    BillingManage,
    AiTelemetry,
    AuditRead,
    SettingsManage,
    TasksManage,
    SystemUsage
  };

  public static bool IsValid(string? key)
    => !string.IsNullOrWhiteSpace(key) && Allowed.Contains(key.Trim());
}
