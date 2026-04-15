using Core.Domain.Entities;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Feedback;

public sealed class FeedbackService(AppDbContext db)
{
  private readonly AppDbContext _db = db;
  private const string ComingSoonCategory = "coming-soon";

  public async Task<FeedbackResult<FeedbackView>> SubmitAsync(CurrentUser actor, CreateFeedbackModel model, CancellationToken ct = default)
  {
    var now = DateTimeOffset.UtcNow;
    var item = new FeedbackItem
    {
      OwnerUserId = actor.UserId,
      Category = model.Category.Trim().ToLowerInvariant(),
      Title = model.Title.Trim(),
      Description = model.Description.Trim(),
      OverallExperienceRating = model.OverallExperienceRating,
      Status = FeedbackStatuses.Open,
      CreatedAtUtc = now,
      UpdatedAtUtc = now
    };

    await _db.FeedbackItems.AddAsync(item, ct);
    await _db.SaveChangesAsync(ct);

    return FeedbackResult<FeedbackView>.Ok(await MapAsync(actor.UserId, item.Id, ct), "Feedback submitted.");
  }

  public async Task<FeedbackResult<PagedFeedbackResult>> ListAsync(CurrentUser actor, FeedbackListQuery query, CancellationToken ct = default)
  {
    var page = Math.Max(1, query.Page);
    var pageSize = Math.Clamp(query.PageSize, 1, 100);

    var feedbackQuery = _db.FeedbackItems
      .AsNoTracking()
      // Coming-soon items share the same table but must not appear in the feedback UI.
      .Where(x => x.Category != ComingSoonCategory)
      .AsQueryable();

    if (!string.IsNullOrWhiteSpace(query.Category))
    {
      var category = query.Category.Trim().ToLowerInvariant();
      feedbackQuery = feedbackQuery.Where(x => x.Category == category);
    }

    if (!string.IsNullOrWhiteSpace(query.Status))
    {
      var status = query.Status.Trim().ToLowerInvariant();
      feedbackQuery = feedbackQuery.Where(x => x.Status == status);
    }

    var totalCount = await feedbackQuery.CountAsync(ct);
    var items = await feedbackQuery
      .OrderByDescending(x => x.UpdatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .ToListAsync(ct);

    var ids = items.Select(x => x.Id).ToList();
    var votes = await _db.FeedbackVotes
      .AsNoTracking()
      .Where(x => ids.Contains(x.FeedbackItemId))
      .GroupBy(x => x.FeedbackItemId)
      .Select(g => new { FeedbackItemId = g.Key, Count = g.Count() })
      .ToListAsync(ct);

    var userVotes = await _db.FeedbackVotes
      .AsNoTracking()
      .Where(x => ids.Contains(x.FeedbackItemId) && x.UserId == actor.UserId)
      .Select(x => x.FeedbackItemId)
      .ToListAsync(ct);

    var voteLookup = votes.ToDictionary(x => x.FeedbackItemId, x => x.Count);
    var votedSet = userVotes.ToHashSet();

    var mapped = items.Select(x => new FeedbackView(
      x.Id,
      x.Category,
      x.Title,
      x.Description,
      x.OverallExperienceRating,
      x.Status,
      x.AdminResolution,
      voteLookup.GetValueOrDefault(x.Id),
      votedSet.Contains(x.Id),
      x.OwnerUserId == actor.UserId,
      x.CreatedAtUtc,
      x.UpdatedAtUtc)).ToList();

    return FeedbackResult<PagedFeedbackResult>.Ok(new PagedFeedbackResult(mapped, totalCount, page, pageSize), "OK");
  }

  public async Task<FeedbackResult<FeedbackView>> ToggleVoteAsync(CurrentUser actor, Guid feedbackId, CancellationToken ct = default)
  {
    var feedback = await _db.FeedbackItems.SingleOrDefaultAsync(x => x.Id == feedbackId, ct);
    if (feedback is null)
    {
      return FeedbackResult<FeedbackView>.Fail("Feedback not found.");
    }

    var existing = await _db.FeedbackVotes
      .SingleOrDefaultAsync(x => x.FeedbackItemId == feedbackId && x.UserId == actor.UserId, ct);

    if (existing is null)
    {
      await _db.FeedbackVotes.AddAsync(new FeedbackVote
      {
        FeedbackItemId = feedbackId,
        UserId = actor.UserId
      }, ct);
    }
    else
    {
      _db.FeedbackVotes.Remove(existing);
    }

    feedback.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    return FeedbackResult<FeedbackView>.Ok(await MapAsync(actor.UserId, feedbackId, ct), existing is null ? "Vote added." : "Vote removed.");
  }

  public async Task<FeedbackResult<FeedbackView>> UpdateStatusAsync(CurrentUser actor, UpdateFeedbackStatusModel model, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return FeedbackResult<FeedbackView>.Fail("Admin role required.");
    }

    var feedback = await _db.FeedbackItems.SingleOrDefaultAsync(x => x.Id == model.FeedbackId, ct);
    if (feedback is null)
    {
      return FeedbackResult<FeedbackView>.Fail("Feedback not found.");
    }

    feedback.Status = model.Status.Trim().ToLowerInvariant();
    feedback.AdminResolution = model.AdminResolution?.Trim() ?? string.Empty;
    feedback.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);

    return FeedbackResult<FeedbackView>.Ok(await MapAsync(actor.UserId, feedback.Id, ct), "Feedback updated.");
  }

  private async Task<FeedbackView> MapAsync(Guid actorUserId, Guid feedbackId, CancellationToken ct)
  {
    var item = await _db.FeedbackItems.AsNoTracking().SingleAsync(x => x.Id == feedbackId, ct);
    var voteCount = await _db.FeedbackVotes.AsNoTracking().CountAsync(x => x.FeedbackItemId == feedbackId, ct);
    var hasVoted = await _db.FeedbackVotes.AsNoTracking().AnyAsync(x => x.FeedbackItemId == feedbackId && x.UserId == actorUserId, ct);

    return new FeedbackView(
      item.Id,
      item.Category,
      item.Title,
      item.Description,
      item.OverallExperienceRating,
      item.Status,
      item.AdminResolution,
      voteCount,
      hasVoted,
      item.OwnerUserId == actorUserId,
      item.CreatedAtUtc,
      item.UpdatedAtUtc);
  }
}
