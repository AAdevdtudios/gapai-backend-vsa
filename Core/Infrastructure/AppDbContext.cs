using Core.Domain.Entities;
using Core.Domain.Entities.Admin;
using Core.Domain.Entities.Adaptive;
using Core.Domain.Entities.Reports;
using Core.Domain.Entities.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
  public DbSet<AppUser> Users => Set<AppUser>();
  public DbSet<Explore> Explores => Set<Explore>();
  public DbSet<Category> Categories => Set<Category>();
  public DbSet<LibraryItem> LibraryItems => Set<LibraryItem>();
  public DbSet<ProjectItem> ProjectItems => Set<ProjectItem>();
  public DbSet<LibraryChunk> LibraryChunks => Set<LibraryChunk>();
  public DbSet<LibraryChatSession> LibraryChatSessions => Set<LibraryChatSession>();
  public DbSet<LibraryChatMessage> LibraryChatMessages => Set<LibraryChatMessage>();
  public DbSet<AdaptiveProgressSignal> AdaptiveProgressSignals => Set<AdaptiveProgressSignal>();
  public DbSet<AdaptiveProgressSnapshot> AdaptiveProgressSnapshots => Set<AdaptiveProgressSnapshot>();
  public DbSet<LibraryInsightSegment> LibraryInsightSegments => Set<LibraryInsightSegment>();
  public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
  public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
  public DbSet<StripeWebhookReceipt> StripeWebhookReceipts => Set<StripeWebhookReceipt>();
  public DbSet<RefreshTokenSession> RefreshTokenSessions => Set<RefreshTokenSession>();
  public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
  public DbSet<UploadedAsset> UploadedAssets => Set<UploadedAsset>();
  public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
  public DbSet<FeedbackItem> FeedbackItems => Set<FeedbackItem>();
  public DbSet<FeedbackVote> FeedbackVotes => Set<FeedbackVote>();
  public DbSet<SupportArticle> SupportArticles => Set<SupportArticle>();
  public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
  public DbSet<SupportTicketNote> SupportTicketNotes => Set<SupportTicketNote>();
  public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();
  public DbSet<AdminRole> AdminRoles => Set<AdminRole>();
  public DbSet<AdminUserRole> AdminUserRoles => Set<AdminUserRole>();
  public DbSet<AdminTask> AdminTasks => Set<AdminTask>();
  public DbSet<AdminTaskAssignment> AdminTaskAssignments => Set<AdminTaskAssignment>();
  public DbSet<AdminFeatureFlag> AdminFeatureFlags => Set<AdminFeatureFlag>();
  public DbSet<AdminNotificationRouting> AdminNotificationRoutings => Set<AdminNotificationRouting>();
  public DbSet<SystemErrorLog> SystemErrorLogs => Set<SystemErrorLog>();
  public DbSet<ReportDocument> ReportDocuments => Set<ReportDocument>();
  public DbSet<ReportSource> ReportSources => Set<ReportSource>();
  public DbSet<ReportVersion> ReportVersions => Set<ReportVersion>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<AppUser>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Email).HasMaxLength(320);
      entity.Property(x => x.Name).HasMaxLength(80);
      entity.Property(x => x.DisplayName).HasMaxLength(80);
      entity.Property(x => x.PasswordHash).HasMaxLength(512);
      entity.Property(x => x.Role).HasMaxLength(32);
      entity.HasIndex(x => x.Email).IsUnique();
      entity.HasIndex(x => x.IsDeleted);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasIndex(x => x.DisplayName);
      entity.HasIndex(x => x.Name);
      entity.HasIndex(x => x.Role);
      entity.HasIndex(x => x.IsSuspended);
      entity.HasIndex(x => x.IsLocked);
    });

    modelBuilder.Entity<RefreshTokenSession>(entity =>
    {
      entity.HasKey(x => x.TokenHash);
      entity.Property(x => x.TokenHash).HasMaxLength(128);
      entity.HasIndex(x => x.UserId);
      entity.HasIndex(x => x.ExpiresAtUtc);
    });

    modelBuilder.Entity<PasswordResetToken>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
      entity.HasIndex(x => x.TokenHash).IsUnique();
      entity.HasIndex(x => x.UserId);
      entity.HasIndex(x => x.ExpiresAtUtc);
      entity.HasIndex(x => x.UsedAtUtc);
    });

    modelBuilder.Entity<StripeWebhookReceipt>(entity =>
    {
      entity.HasKey(x => x.EventId);
      entity.Property(x => x.EventId).HasMaxLength(255).IsRequired();
      entity.Property(x => x.EventType).HasMaxLength(128).IsRequired();
      entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
      entity.Property(x => x.Error).HasMaxLength(1000);
      entity.HasIndex(x => x.ReceivedAtUtc);
    });

    modelBuilder.Entity<Explore>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Title).HasMaxLength(200);
      entity.Property(x => x.Description).HasMaxLength(2000);
      entity.Property(x => x.Copyright).HasMaxLength(500);
      entity.Property(x => x.Url).HasMaxLength(1000);
      entity.HasIndex(x => x.CategoryId);
    });

    modelBuilder.Entity<Category>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Name).HasMaxLength(100);
      entity.Property(x => x.Description).HasMaxLength(500);
      entity.HasIndex(x => x.Name).IsUnique();
    });

    modelBuilder.Entity<LibraryItem>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Title).HasMaxLength(200);
      entity.Property(x => x.DocsUrl).HasMaxLength(1000);
      entity.Property(x => x.Url).HasMaxLength(1000);
      entity.Property(x => x.Content).HasColumnType("text");
      entity.Property(x => x.AiSummary).HasColumnType("text");
      entity.Property(x => x.AiInsightVersion).HasMaxLength(64);
      entity.Property(x => x.IngestionStatus).HasMaxLength(32);
      entity.Property(x => x.IngestionError).HasMaxLength(400);
      entity.Property(x => x.LibraryItemType)
        .HasConversion<int>()
        .IsRequired();

      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.ProjectId);
      entity.HasIndex(x => x.IsDeleted);
      entity.HasIndex(x => x.LibraryItemType);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasIndex(x => x.UpdatedAtUtc);

      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Restrict);

      entity.HasOne<ProjectItem>()
        .WithMany()
        .HasForeignKey(x => x.ProjectId)
        .OnDelete(DeleteBehavior.SetNull);
    });

    modelBuilder.Entity<UploadedAsset>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();
      entity.Property(x => x.Url).HasMaxLength(1000).IsRequired();
      entity.Property(x => x.FileName).HasMaxLength(255).IsRequired();
      entity.Property(x => x.ContentType).HasMaxLength(255).IsRequired();
      entity.Property(x => x.Purpose).HasMaxLength(64).IsRequired();
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.LibraryItemId);
      entity.HasIndex(x => x.StorageKey).IsUnique();
      entity.HasIndex(x => x.Url);

      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);

      entity.HasOne<LibraryItem>()
        .WithMany()
        .HasForeignKey(x => x.LibraryItemId)
        .OnDelete(DeleteBehavior.SetNull);
    });

    modelBuilder.Entity<ActivityLog>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.ActivityType).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
      entity.Property(x => x.Data).HasMaxLength(1000);
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.ProjectId);
      entity.HasIndex(x => x.LibraryItemId);
      entity.HasIndex(x => x.CreatedAtUtc);

      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);

      entity.HasOne<ProjectItem>()
        .WithMany()
        .HasForeignKey(x => x.ProjectId)
        .OnDelete(DeleteBehavior.SetNull);

      entity.HasOne<LibraryItem>()
        .WithMany()
        .HasForeignKey(x => x.LibraryItemId)
        .OnDelete(DeleteBehavior.SetNull);
    });

    modelBuilder.Entity<FeedbackItem>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Category).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
      entity.Property(x => x.Description).HasColumnType("text").IsRequired();
      entity.Property(x => x.MetadataJson).HasColumnType("text");
      entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
      entity.Property(x => x.AdminResolution).HasColumnType("text");
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.Category);
      entity.HasIndex(x => x.Status);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<FeedbackVote>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.HasIndex(x => x.FeedbackItemId);
      entity.HasIndex(x => x.UserId);
      entity.HasIndex(x => new { x.FeedbackItemId, x.UserId }).IsUnique();
      entity.HasOne<FeedbackItem>()
        .WithMany()
        .HasForeignKey(x => x.FeedbackItemId)
        .OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.UserId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<SupportArticle>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Category).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Question).HasMaxLength(300).IsRequired();
      entity.Property(x => x.Answer).HasColumnType("text").IsRequired();
      entity.HasIndex(x => x.Category);
      entity.HasIndex(x => x.SortOrder);
      entity.HasIndex(x => x.IsPublished);
    });

    modelBuilder.Entity<SupportTicket>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
      entity.Property(x => x.Description).HasColumnType("text").IsRequired();
      entity.Property(x => x.Module).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Priority).HasMaxLength(16).IsRequired();
      entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
      entity.Property(x => x.ResolutionReason).HasMaxLength(64);
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.AssigneeUserId);
      entity.HasIndex(x => x.Status);
      entity.HasIndex(x => x.Priority);
      entity.HasIndex(x => x.UpdatedAtUtc);
      entity.HasIndex(x => x.Module);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<SupportTicketNote>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Note).HasColumnType("text").IsRequired();
      entity.HasIndex(x => x.TicketId);
      entity.HasIndex(x => x.AuthorUserId);
      entity.HasOne<SupportTicket>()
        .WithMany()
        .HasForeignKey(x => x.TicketId)
        .OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.AuthorUserId)
        .OnDelete(DeleteBehavior.Restrict);
    });

    modelBuilder.Entity<AdminAuditLog>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.ActorEmail).HasMaxLength(320).IsRequired();
      entity.Property(x => x.ActorDisplayName).HasMaxLength(80).IsRequired();
      entity.Property(x => x.Action).HasMaxLength(128).IsRequired();
      entity.Property(x => x.TargetType).HasMaxLength(64).IsRequired();
      entity.Property(x => x.TargetId).HasMaxLength(128);
      entity.Property(x => x.BeforeSummary).HasColumnType("text");
      entity.Property(x => x.AfterSummary).HasColumnType("text");
      entity.Property(x => x.RequestId).HasMaxLength(128);
      entity.Property(x => x.IpAddress).HasMaxLength(64);
      entity.Property(x => x.UserAgent).HasMaxLength(512);
      entity.HasIndex(x => x.ActorUserId);
      entity.HasIndex(x => x.Action);
      entity.HasIndex(x => x.TargetType);
      entity.HasIndex(x => x.TargetId);
      entity.HasIndex(x => x.TimestampUtc);
    });

    modelBuilder.Entity<AdminFeatureFlag>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Key).HasMaxLength(128).IsRequired();
      entity.Property(x => x.Description).HasMaxLength(400);
      entity.HasIndex(x => x.Key).IsUnique();
      entity.HasIndex(x => x.UpdatedAtUtc);
    });

    modelBuilder.Entity<AdminNotificationRouting>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.DefaultEmail).HasMaxLength(320);
      entity.Property(x => x.EscalationEmail).HasMaxLength(320);
      entity.Property(x => x.WebhookUrl).HasMaxLength(1000);
    });

    modelBuilder.Entity<SystemErrorLog>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Service).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Endpoint).HasMaxLength(256).IsRequired();
      entity.Property(x => x.ErrorCode).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Message).HasMaxLength(1000).IsRequired();
      entity.Property(x => x.Tag).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Location).HasMaxLength(64).IsRequired();
      entity.Property(x => x.TraceId).HasMaxLength(128);
      entity.Property(x => x.MetadataJson).HasColumnType("text");
      entity.HasIndex(x => x.Service);
      entity.HasIndex(x => x.Endpoint);
      entity.HasIndex(x => x.ErrorCode);
      entity.HasIndex(x => x.Tag);
      entity.HasIndex(x => x.Location);
      entity.HasIndex(x => x.LastSeenUtc);
      entity.HasIndex(x => x.UserId);
    });

    modelBuilder.Entity<ReportDocument>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
      entity.Property(x => x.Prompt).HasColumnType("text").IsRequired();
      entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.ProjectId);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasIndex(x => x.UpdatedAtUtc);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<ProjectItem>()
        .WithMany()
        .HasForeignKey(x => x.ProjectId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<ReportSource>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.SourceType).HasMaxLength(32).IsRequired();
      entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
      entity.Property(x => x.Url).HasMaxLength(1000);
      entity.Property(x => x.ExtractedText).HasColumnType("text");
      entity.HasIndex(x => x.ReportId);
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.LibraryItemId);
      entity.HasOne<ReportDocument>()
        .WithMany()
        .HasForeignKey(x => x.ReportId)
        .OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<LibraryItem>()
        .WithMany()
        .HasForeignKey(x => x.LibraryItemId)
        .OnDelete(DeleteBehavior.SetNull);
    });

    modelBuilder.Entity<ReportVersion>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.ContentMarkdown).HasColumnType("text").IsRequired();
      entity.Property(x => x.ChartsJson).HasColumnType("text");
      entity.Property(x => x.ValidationJson).HasColumnType("text");
      entity.HasIndex(x => x.ReportId);
      entity.HasIndex(x => new { x.ReportId, x.Version }).IsUnique();
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasOne<ReportDocument>()
        .WithMany()
        .HasForeignKey(x => x.ReportId)
        .OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<AdminRole>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Name).HasMaxLength(64).IsRequired();
      entity.Property(x => x.Description).HasMaxLength(400);
      entity.Property(x => x.FeatureKeysJson).HasColumnType("text").IsRequired();
      entity.HasIndex(x => x.Name).IsUnique();
    });

    modelBuilder.Entity<AdminUserRole>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.HasIndex(x => x.UserId);
      entity.HasIndex(x => x.RoleId);
      entity.HasIndex(x => new { x.UserId, x.RoleId }).IsUnique();
    });

    modelBuilder.Entity<AdminTask>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Route).HasMaxLength(256).IsRequired();
      entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
      entity.Property(x => x.Description).HasMaxLength(2000);
      entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
      entity.HasIndex(x => x.Route);
      entity.HasIndex(x => x.Status);
      entity.HasIndex(x => x.DueAtUtc);
    });

    modelBuilder.Entity<AdminTaskAssignment>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.HasIndex(x => x.TaskId);
      entity.HasIndex(x => x.UserId);
      entity.HasIndex(x => new { x.TaskId, x.UserId }).IsUnique();
    });

    modelBuilder.Entity<SubscriptionPlan>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Code).HasMaxLength(32).IsRequired();
      entity.Property(x => x.Name).HasMaxLength(64).IsRequired();
      entity.Property(x => x.AllowedChatTiersJson).HasColumnType("text").IsRequired();
      entity.Property(x => x.MarketingFeaturesCsv).HasColumnType("text");
      entity.Property(x => x.MarketingCtaUrl).HasMaxLength(1000);
      entity.HasIndex(x => x.Code).IsUnique();
      entity.HasIndex(x => x.SortOrder);
    });

    modelBuilder.Entity<UserSubscription>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.PlanCode).HasMaxLength(32).IsRequired();
      entity.Property(x => x.Provider).HasMaxLength(32).IsRequired();
      entity.Property(x => x.ProviderCustomerId).HasMaxLength(128);
      entity.Property(x => x.ProviderSubscriptionId).HasMaxLength(128);
      entity.Property(x => x.Status).HasConversion<int>().IsRequired();
      entity.HasIndex(x => x.UserId).IsUnique();
      entity.HasIndex(x => x.PlanCode);
      entity.HasIndex(x => x.Status);
      entity.HasIndex(x => x.CurrentPeriodEndUtc);
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.UserId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<ProjectItem>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Title).HasMaxLength(200);
      entity.Property(x => x.Description).HasMaxLength(2000);
      entity.Property(x => x.Color).HasMaxLength(6);
      entity.Property(x => x.Icon).HasConversion<int>().IsRequired();
      entity.HasOne<AppUser>()
        .WithMany()
        .HasForeignKey(x => x.OwnerUserId)
        .OnDelete(DeleteBehavior.Restrict);
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.IsDeleted);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasIndex(x => x.UpdatedAtUtc);
    });

    modelBuilder.Entity<LibraryChunk>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Text).IsRequired();
      entity.Property(x => x.Embedding).HasColumnType("real[]");
      entity.HasIndex(x => x.LibraryItemId);
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasOne(x => x.LibraryItem)
        .WithMany()
        .HasForeignKey(x => x.LibraryItemId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<LibraryChatSession>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.LibraryItemId);
      entity.HasOne(x => x.LibraryItem)
        .WithMany()
        .HasForeignKey(x => x.LibraryItemId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<LibraryChatMessage>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Content).IsRequired();
      entity.Property(x => x.Role).HasConversion<int>().IsRequired();
      entity.HasIndex(x => x.SessionId);
      entity.HasOne(x => x.Session)
        .WithMany(x => x.Messages)
        .HasForeignKey(x => x.SessionId)
        .OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<AdaptiveProgressSignal>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Source).HasConversion<int>().IsRequired();
      entity.Property(x => x.MetadataJson).HasColumnType("text");
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.ProjectId);
      entity.HasIndex(x => x.CreatedAtUtc);
    });

    modelBuilder.Entity<AdaptiveProgressSnapshot>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.ModelVersion).HasMaxLength(64).IsRequired();
      entity.Property(x => x.WeightsJson).HasColumnType("text").IsRequired();
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.ProjectId);
      entity.HasIndex(x => x.CreatedAtUtc);
    });

    modelBuilder.Entity<LibraryInsightSegment>(entity =>
    {
      entity.HasKey(x => x.Id);
      entity.Property(x => x.Heading).HasMaxLength(200).IsRequired();
      entity.Property(x => x.Summary).HasColumnType("text").IsRequired();
      entity.Property(x => x.KeywordsJson).HasColumnType("text").IsRequired();
      entity.HasIndex(x => x.LibraryItemId);
      entity.HasIndex(x => x.OwnerUserId);
      entity.HasIndex(x => x.CreatedAtUtc);
      entity.HasOne<LibraryItem>()
        .WithMany()
        .HasForeignKey(x => x.LibraryItemId)
        .OnDelete(DeleteBehavior.Cascade);
    });
  }
}
