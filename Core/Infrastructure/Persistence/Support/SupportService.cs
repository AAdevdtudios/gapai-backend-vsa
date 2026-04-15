using Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Support;

public sealed class SupportService(AppDbContext db)
{
  private readonly AppDbContext _db = db;

  private static readonly (string Category, string Question, string Answer, int SortOrder)[] SeedArticles =
  [
    (SupportCategories.Library, "How do I upload study materials to my Library?", "Open Library, choose upload or create, then add a note, link, or document. Documents can be uploaded first through the uploads flow and then attached to a library item.", 1),
    (SupportCategories.AiChat, "How does the AI Chat use my study materials?", "AI Chat uses the content already stored and processed from your library items. It retrieves relevant chunks and answers based on those materials.", 2),
    (SupportCategories.Questions, "Can I generate questions from specific topics?", "Yes. Use the adaptive questions flow and set a focus area. The system uses your project materials and progress to choose relevant question sets.", 3),
    (SupportCategories.Projects, "How do Projects help organise my study?", "Projects group related notes, documents, and links so adaptive questions, chat, and analytics can work per study goal or subject.", 4),
    (SupportCategories.Timetable, "How does the Timetable generator work?", "The timetable generator uses your subject priorities, deadlines, study hours, and unavailable slots to build a constrained study schedule.", 5),
    (SupportCategories.Account, "Is my data secure and private?", "Your account data is tied to your authenticated user and project ownership checks. Access to protected data requires a valid token.", 6),
    (SupportCategories.General, "Can I collaborate with other students?", "Not yet. The current platform is user-owned and private by default. Collaboration features can be added later.", 7),
    (SupportCategories.Library, "What file formats are supported for upload?", "Notes can store text content and note images. Documents currently support the configured library document upload flow, with PDF being the safest supported AI ingestion format.", 8)
  ];

  public async Task SeedDefaultsIfMissingAsync(CancellationToken ct = default)
  {
    if (await _db.SupportArticles.AnyAsync(ct))
    {
      return;
    }

    var now = DateTimeOffset.UtcNow;
    var entities = SeedArticles.Select(x => new SupportArticle
    {
      Category = x.Category,
      Question = x.Question,
      Answer = x.Answer,
      SortOrder = x.SortOrder,
      CreatedAtUtc = now,
      UpdatedAtUtc = now,
      IsPublished = true
    }).ToList();

    await _db.SupportArticles.AddRangeAsync(entities, ct);
    await _db.SaveChangesAsync(ct);
  }

  public async Task<SupportListResult> ListAsync(string? category, CancellationToken ct = default)
  {
    var normalized = string.IsNullOrWhiteSpace(category) ? SupportCategories.All : category.Trim().ToLowerInvariant();

    var query = _db.SupportArticles
      .AsNoTracking()
      .Where(x => x.IsPublished);

    if (normalized != SupportCategories.All)
    {
      query = query.Where(x => x.Category == normalized);
    }

    var items = await query
      .OrderBy(x => x.SortOrder)
      .ThenBy(x => x.Question)
      .Select(x => new SupportArticleDto(x.Id, x.Category, x.Question, x.Answer, x.SortOrder, x.UpdatedAtUtc))
      .ToListAsync(ct);

    return new SupportListResult(SupportCategories.Ordered, items);
  }
}
