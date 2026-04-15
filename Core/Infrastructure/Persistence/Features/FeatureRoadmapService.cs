using System.Text.Json;
using Core.Domain.Entities;
using Core.Infrastructure.Admin;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Features;

public sealed class FeatureRoadmapService(AppDbContext db)
{
  private const string ComingSoonCategory = "coming-soon";
  private const string FeatureRequestCategory = Core.Infrastructure.Persistence.Feedback.FeedbackCategories.FeatureRequest;

  private readonly AppDbContext _db = db;

  // Actor is optional: the feature requests list is public, but voting/hasVoted requires auth.
  public async Task<PagedResponse<FeatureCard>> ListFeatureRequestsAsync(CurrentUser? actor, int page, int pageSize, CancellationToken ct)
  {
    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize, 1, 100);

    var query = _db.FeedbackItems
      .AsNoTracking()
      .Where(x => x.Category == FeatureRequestCategory)
      .OrderByDescending(x => x.UpdatedAtUtc);

    var totalCount = await query.CountAsync(ct);
    var items = await query
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .ToListAsync(ct);

    return await MapToCardsAsync(actor?.UserId, items, totalCount, page, pageSize, isComingSoon: false, ct);
  }

  // Actor is optional: the coming-soon list is public, but voting/hasVoted requires auth.
  public async Task<PagedResponse<FeatureCard>> ListComingSoonAsync(CurrentUser? actor, int page, int pageSize, CancellationToken ct)
  {
    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize, 1, 100);

    var query = _db.FeedbackItems
      .AsNoTracking()
      .Where(x => x.Category == ComingSoonCategory)
      .OrderByDescending(x => x.UpdatedAtUtc);

    var totalCount = await query.CountAsync(ct);
    var items = await query
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .ToListAsync(ct);

    return await MapToCardsAsync(actor?.UserId, items, totalCount, page, pageSize, isComingSoon: true, ct);
  }

  public async Task<(bool Success, string Message, FeatureCard? Data)> CreateComingSoonAsync(
    CurrentUser actor,
    CreateComingSoonModel model,
    CancellationToken ct)
  {
    if (actor.Role is not ("admin" or "superadmin"))
    {
      return (false, "Admin role required.", null);
    }

    var now = DateTimeOffset.UtcNow;
    var item = new FeedbackItem
    {
      OwnerUserId = actor.UserId,
      Category = ComingSoonCategory,
      Title = model.Title.Trim(),
      Description = model.Description.Trim(),
      MetadataJson = JsonSerializer.Serialize(new FeatureMetadata(
        model.Icon,
        model.LongDescription,
        model.Status,
        model.Eta,
        model.Category)),
      OverallExperienceRating = 5,
      Status = "open",
      AdminResolution = string.Empty,
      CreatedAtUtc = now,
      UpdatedAtUtc = now
    };

    await _db.FeedbackItems.AddAsync(item, ct);
    await _db.SaveChangesAsync(ct);

    var card = await MapSingleAsync(actor.UserId, item, isComingSoon: true, ct);
    return (true, "Created", card);
  }

  public async Task<(bool Success, string Message, FeatureCard? Data)> PatchComingSoonAsync(
    CurrentUser actor,
    Guid id,
    PatchComingSoonModel model,
    CancellationToken ct)
  {
    if (actor.Role is not ("admin" or "superadmin"))
    {
      return (false, "Admin role required.", null);
    }

    var item = await _db.FeedbackItems.SingleOrDefaultAsync(x => x.Id == id && x.Category == ComingSoonCategory, ct);
    if (item is null)
    {
      return (false, "Coming soon item not found.", null);
    }

    var meta = ParseMetadata(item.MetadataJson);

    if (model.Title is not null) item.Title = model.Title.Trim();
    if (model.Description is not null) item.Description = model.Description.Trim();
    if (model.Icon is not null) meta = meta with { Icon = model.Icon };
    if (model.LongDescription is not null) meta = meta with { LongDescription = model.LongDescription };
    if (model.Status is not null) meta = meta with { Status = model.Status };
    if (model.Eta is not null) meta = meta with { Eta = model.Eta };
    if (model.Category is not null) meta = meta with { Category = model.Category };

    item.MetadataJson = JsonSerializer.Serialize(meta);
    item.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    var card = await MapSingleAsync(actor.UserId, item, isComingSoon: true, ct);
    return (true, "Updated", card);
  }

  public async Task<(bool Success, string Message, FeatureCard? Data)> PromoteFeatureRequestAsync(
    CurrentUser actor,
    Guid feedbackId,
    PromoteToComingSoonModel model,
    CancellationToken ct)
  {
    if (actor.Role is not ("admin" or "superadmin"))
    {
      return (false, "Admin role required.", null);
    }

    var item = await _db.FeedbackItems.SingleOrDefaultAsync(x => x.Id == feedbackId && x.Category == FeatureRequestCategory, ct);
    if (item is null)
    {
      return (false, "Feature request not found.", null);
    }

    // Move it out of feature requests list and into coming soon list.
    item.Category = ComingSoonCategory;

    var meta = new FeatureMetadata(
      model.Icon,
      model.LongDescription,
      model.Status,
      model.Eta,
      model.Category);

    item.MetadataJson = JsonSerializer.Serialize(meta);
    item.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    var card = await MapSingleAsync(actor.UserId, item, isComingSoon: true, ct);
    return (true, "Promoted", card);
  }

  private async Task<PagedResponse<FeatureCard>> MapToCardsAsync(
    Guid? actorUserId,
    IReadOnlyList<FeedbackItem> items,
    int totalCount,
    int page,
    int pageSize,
    bool isComingSoon,
    CancellationToken ct)
  {
    var ids = items.Select(x => x.Id).ToList();

    var votes = await _db.FeedbackVotes
      .AsNoTracking()
      .Where(x => ids.Contains(x.FeedbackItemId))
      .GroupBy(x => x.FeedbackItemId)
      .Select(g => new { FeedbackItemId = g.Key, Count = g.Count() })
      .ToListAsync(ct);

    List<Guid> userVotes = [];
    if (actorUserId is not null)
    {
      userVotes = await _db.FeedbackVotes
        .AsNoTracking()
        .Where(x => ids.Contains(x.FeedbackItemId) && x.UserId == actorUserId.Value)
        .Select(x => x.FeedbackItemId)
        .ToListAsync(ct);
    }

    var voteLookup = votes.ToDictionary(x => x.FeedbackItemId, x => x.Count);
    var votedSet = userVotes.ToHashSet();

    var mapped = items.Select(x =>
    {
      var meta = ParseMetadata(x.MetadataJson);
      var defaults = isComingSoon
        ? meta
        : meta with
        {
          Status = string.IsNullOrWhiteSpace(meta.Status) ? "exploring" : meta.Status,
          Category = string.IsNullOrWhiteSpace(meta.Category) ? "General" : meta.Category,
          Icon = string.IsNullOrWhiteSpace(meta.Icon) ? "i-lucide-sparkles" : meta.Icon,
          LongDescription = string.IsNullOrWhiteSpace(meta.LongDescription) ? x.Description : meta.LongDescription
        };

      return new FeatureCard(
        x.Id,
        defaults.Icon ?? "i-lucide-sparkles",
        x.Title,
        x.Description,
        defaults.LongDescription ?? x.Description,
        defaults.Status ?? "exploring",
        defaults.Eta,
        defaults.Category ?? "General",
        voteLookup.GetValueOrDefault(x.Id),
        votedSet.Contains(x.Id),
        isComingSoon,
        x.CreatedAtUtc,
        x.UpdatedAtUtc);
    }).ToList();

    return new PagedResponse<FeatureCard>(mapped.Count, totalCount, page, pageSize, mapped);
  }

  private async Task<FeatureCard> MapSingleAsync(Guid? actorUserId, FeedbackItem item, bool isComingSoon, CancellationToken ct)
  {
    var voteCount = await _db.FeedbackVotes.AsNoTracking().CountAsync(x => x.FeedbackItemId == item.Id, ct);
    var hasVoted = actorUserId is not null && await _db.FeedbackVotes
      .AsNoTracking()
      .AnyAsync(x => x.FeedbackItemId == item.Id && x.UserId == actorUserId.Value, ct);
    var meta = ParseMetadata(item.MetadataJson);

    var defaults = isComingSoon
      ? meta
      : meta with
      {
        Status = string.IsNullOrWhiteSpace(meta.Status) ? "exploring" : meta.Status,
        Category = string.IsNullOrWhiteSpace(meta.Category) ? "General" : meta.Category,
        Icon = string.IsNullOrWhiteSpace(meta.Icon) ? "i-lucide-sparkles" : meta.Icon,
        LongDescription = string.IsNullOrWhiteSpace(meta.LongDescription) ? item.Description : meta.LongDescription
      };

    return new FeatureCard(
      item.Id,
      defaults.Icon ?? "i-lucide-sparkles",
      item.Title,
      item.Description,
      defaults.LongDescription ?? item.Description,
      defaults.Status ?? "exploring",
      defaults.Eta,
      defaults.Category ?? "General",
      voteCount,
      hasVoted,
      isComingSoon,
      item.CreatedAtUtc,
      item.UpdatedAtUtc);
  }

  private static FeatureMetadata ParseMetadata(string? json)
  {
    if (string.IsNullOrWhiteSpace(json))
    {
      return new FeatureMetadata(null, null, null, null, null);
    }

    try
    {
      return JsonSerializer.Deserialize<FeatureMetadata>(json) ?? new FeatureMetadata(null, null, null, null, null);
    }
    catch
    {
      return new FeatureMetadata(null, null, null, null, null);
    }
  }
}

public sealed record FeatureCard(
  Guid Id,
  string Icon,
  string Title,
  string Description,
  string LongDescription,
  string Status,
  string? Eta,
  string Category,
  int Upvotes,
  bool HasVoted,
  bool IsComingSoon,
  DateTimeOffset CreatedAtUtc,
  DateTimeOffset UpdatedAtUtc);

public sealed record FeatureMetadata(
  string? Icon,
  string? LongDescription,
  string? Status,
  string? Eta,
  string? Category);

public sealed record CreateComingSoonModel(
  string Title,
  string Description,
  string Icon,
  string LongDescription,
  string Status,
  string? Eta,
  string Category);

public sealed record PatchComingSoonModel(
  string? Title,
  string? Description,
  string? Icon,
  string? LongDescription,
  string? Status,
  string? Eta,
  string? Category);

public sealed record PromoteToComingSoonModel(
  string Icon,
  string LongDescription,
  string Status,
  string? Eta,
  string Category);
