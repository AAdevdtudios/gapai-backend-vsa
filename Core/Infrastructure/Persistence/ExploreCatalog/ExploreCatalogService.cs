using Core.Domain.Entities;
using Core.Infrastructure.Caching;
using Core.Infrastructure;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.ExploreCatalog;

public sealed class ExploreCatalogService(AppDbContext db, RedisCatalogCache cache)
{
  private readonly AppDbContext _db = db;
  private readonly RedisCatalogCache _cache = cache;
  private const string CategoriesScope = "categories";
  private const string ExploresScope = "explores";
  private static readonly (string Name, string Description, string[] Domains, string[] Keywords)[] SeedCatalog =
  [
    ("Biology", "Biology notes, laboratory reports, cellular biology, ecology and genetics.", ["docsity.com", "edubirdie.com", "researchhub.com", "academia.edu"], ["cell biology", "genetics", "photosynthesis", "ecology", "microbiology"]),
    ("Chemistry", "Organic, physical and inorganic chemistry resources for revision and assignments.", ["docsity.com", "researchhub.com", "studocu.com", "edubirdie.com"], ["organic chemistry", "mole concept", "equilibrium", "electrochemistry", "stoichiometry"]),
    ("Physics", "Mechanics, electricity, optics, thermodynamics and modern physics material.", ["docsity.com", "researchgate.net", "researchhub.com", "studocu.com"], ["mechanics", "waves", "electricity", "optics", "thermodynamics"]),
    ("Mathematics", "Algebra, calculus, statistics and discrete mathematics study resources.", ["docsity.com", "studocu.com", "researchhub.com", "edubirdie.com"], ["algebra", "calculus", "probability", "statistics", "geometry"]),
    ("Computer Science", "Algorithms, operating systems, databases, AI and software engineering content.", ["docsity.com", "github.com", "researchhub.com", "studocu.com"], ["algorithms", "databases", "operating systems", "machine learning", "software engineering"]),
    ("Economics", "Microeconomics, macroeconomics, development and econometrics resources.", ["docsity.com", "researchhub.com", "edubirdie.com", "academia.edu"], ["microeconomics", "macroeconomics", "inflation", "market structure", "econometrics"]),
    ("Business", "Accounting, marketing, management, entrepreneurship and strategy content.", ["docsity.com", "studocu.com", "edubirdie.com", "academia.edu"], ["marketing", "accounting", "management", "finance", "strategy"]),
    ("Medicine", "Anatomy, physiology, pathology and public health resources.", ["researchhub.com", "docsity.com", "studocu.com", "academia.edu"], ["anatomy", "physiology", "pathology", "pharmacology", "public health"]),
    ("Law", "Case briefs, constitutional law, criminal law and legal research materials.", ["docsity.com", "lawteacher.net", "studocu.com", "edubirdie.com"], ["constitutional law", "criminal law", "contract law", "tort", "legal method"]),
    ("Psychology", "Cognitive, social, developmental and abnormal psychology resources.", ["docsity.com", "researchhub.com", "studocu.com", "academia.edu"], ["cognitive psychology", "developmental psychology", "social psychology", "memory", "research methods"]),
    ("Engineering", "Civil, electrical, mechanical and systems engineering study material.", ["docsity.com", "researchhub.com", "studocu.com", "academia.edu"], ["structural analysis", "circuits", "materials science", "fluid mechanics", "control systems"]),
    ("Humanities", "History, literature, philosophy and social studies content.", ["docsity.com", "edubirdie.com", "academia.edu", "researchhub.com"], ["history", "literature", "philosophy", "critical analysis", "essay methods"])
  ];

  public async Task<CatalogResult<Category>> CreateCategoryAsync(CurrentUser actor, CreateCategoryModel model, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return CatalogResult<Category>.Fail(CatalogFailure.Forbidden, "Admin role required.");
    }

    var name = model.Name.Trim();
    if (await _db.Categories.AnyAsync(x => x.Name.ToLower() == name.ToLower(), ct))
    {
      return CatalogResult<Category>.Fail(CatalogFailure.Conflict, "Category name already exists.");
    }

    var category = new Category
    {
      Name = name,
      Description = model.Description.Trim(),
      CreatedAtUtc = DateTimeOffset.UtcNow
    };

    _db.Categories.Add(category);
    await _db.SaveChangesAsync(ct);
    await _cache.InvalidateAsync(CategoriesScope, ct);

    return CatalogResult<Category>.Ok(category, "Category created.");
  }

  public async Task<CatalogResult<Category>> UpdateCategoryAsync(CurrentUser actor, UpdateCategoryModel model, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return CatalogResult<Category>.Fail(CatalogFailure.Forbidden, "Admin role required.");
    }

    var category = await _db.Categories.FirstOrDefaultAsync(x => x.Id == model.CategoryId, ct);
    if (category is null)
    {
      return CatalogResult<Category>.Fail(CatalogFailure.NotFound, "Category not found.");
    }

    var newName = model.Name.Trim();
    var duplicate = await _db.Categories.AnyAsync(x => x.Id != model.CategoryId && x.Name.ToLower() == newName.ToLower(), ct);
    if (duplicate)
    {
      return CatalogResult<Category>.Fail(CatalogFailure.Conflict, "Another category already uses this name.");
    }

    category.Name = newName;
    category.Description = model.Description.Trim();
    await _db.SaveChangesAsync(ct);
    await _cache.InvalidateAsync(CategoriesScope, ct);

    return CatalogResult<Category>.Ok(category, "Category updated.");
  }

  public async Task<CatalogResult<bool>> DeleteCategoryAsync(CurrentUser actor, Guid categoryId, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return CatalogResult<bool>.Fail(CatalogFailure.Forbidden, "Admin role required.");
    }

    var category = await _db.Categories.FirstOrDefaultAsync(x => x.Id == categoryId, ct);
    if (category is null)
    {
      return CatalogResult<bool>.Fail(CatalogFailure.NotFound, "Category not found.");
    }

    var hasExplores = await _db.Explores.AnyAsync(x => x.CategoryId == categoryId, ct);
    if (hasExplores)
    {
      return CatalogResult<bool>.Fail(CatalogFailure.Conflict, "Cannot delete category while explores still reference it.");
    }

    _db.Categories.Remove(category);
    await _db.SaveChangesAsync(ct);
    await _cache.InvalidateAsync(CategoriesScope, ct);

    return CatalogResult<bool>.Ok(true, "Category deleted.");
  }

  public async Task<CatalogResult<Explore>> CreateExploreAsync(CurrentUser actor, CreateExploreModel model, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return CatalogResult<Explore>.Fail(CatalogFailure.Forbidden, "Admin role required.");
    }

    var categoryExists = await _db.Categories.AnyAsync(x => x.Id == model.CategoryId, ct);
    if (!categoryExists)
    {
      return CatalogResult<Explore>.Fail(CatalogFailure.Validation, "Invalid category id.");
    }

    var now = DateTimeOffset.UtcNow;
    var explore = new Explore
    {
      Title = model.Title.Trim(),
      Description = model.Description.Trim(),
      Copyright = model.Copyright.Trim(),
      Url = model.Url.Trim(),
      CategoryId = model.CategoryId,
      CreatedAtUtc = now,
      UpdatedAtUtc = now
    };

    _db.Explores.Add(explore);
    await _db.SaveChangesAsync(ct);
    await _cache.InvalidateAsync(ExploresScope, ct);

    return CatalogResult<Explore>.Ok(explore, "Explore item created.");
  }

  public async Task<CatalogResult<Explore>> UpdateExploreAsync(CurrentUser actor, UpdateExploreModel model, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return CatalogResult<Explore>.Fail(CatalogFailure.Forbidden, "Admin role required.");
    }

    var explore = await _db.Explores.FirstOrDefaultAsync(x => x.Id == model.ExploreId, ct);
    if (explore is null)
    {
      return CatalogResult<Explore>.Fail(CatalogFailure.NotFound, "Explore item not found.");
    }

    var categoryExists = await _db.Categories.AnyAsync(x => x.Id == model.CategoryId, ct);
    if (!categoryExists)
    {
      return CatalogResult<Explore>.Fail(CatalogFailure.Validation, "Invalid category id.");
    }

    explore.Title = model.Title.Trim();
    explore.Description = model.Description.Trim();
    explore.Copyright = model.Copyright.Trim();
    explore.Url = model.Url.Trim();
    explore.CategoryId = model.CategoryId;
    explore.UpdatedAtUtc = DateTimeOffset.UtcNow;

    await _db.SaveChangesAsync(ct);
    await _cache.InvalidateAsync(ExploresScope, ct);

    return CatalogResult<Explore>.Ok(explore, "Explore item updated.");
  }

  public async Task<CatalogResult<bool>> DeleteExploreAsync(CurrentUser actor, Guid exploreId, CancellationToken ct = default)
  {
    if (!actor.IsAdmin)
    {
      return CatalogResult<bool>.Fail(CatalogFailure.Forbidden, "Admin role required.");
    }

    var explore = await _db.Explores.FirstOrDefaultAsync(x => x.Id == exploreId, ct);
    if (explore is null)
    {
      return CatalogResult<bool>.Fail(CatalogFailure.NotFound, "Explore item not found.");
    }

    _db.Explores.Remove(explore);
    await _db.SaveChangesAsync(ct);
    await _cache.InvalidateAsync(ExploresScope, ct);

    return CatalogResult<bool>.Ok(true, "Explore item deleted.");
  }

  public async Task<PagedCatalogResult<Category>> ListCategoriesAsync(CategoryListQuery query, CancellationToken ct = default)
  {
    var page = Math.Max(1, query.Page);
    var pageSize = Math.Clamp(query.PageSize, 1, 100);
    var version = await _cache.GetVersionAsync(CategoriesScope, ct);
    var cacheKey = $"catalog:categories:list:v{version}:search={Normalize(query.Search)}:page={page}:size={pageSize}";
    var cached = await _cache.GetAsync<PagedCatalogResult<Category>>(cacheKey, ct);
    if (cached is not null)
    {
      return cached;
    }

    var categories = _db.Categories.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(query.Search))
    {
      var term = query.Search.Trim().ToLower();
      categories = categories.Where(x => x.Name.ToLower().Contains(term) || x.Description.ToLower().Contains(term));
    }

    var totalCount = await categories.CountAsync(ct);
    var items = await categories
      .OrderBy(x => x.Name)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .ToListAsync(ct);

    var result = new PagedCatalogResult<Category>(items, totalCount, page, pageSize);
    await _cache.SetAsync(cacheKey, result, ct);
    return result;
  }

  public async Task<CatalogResult<Category>> GetCategoryByIdAsync(Guid categoryId, CancellationToken ct = default)
  {
    var version = await _cache.GetVersionAsync(CategoriesScope, ct);
    var cacheKey = $"catalog:categories:get:v{version}:{categoryId:D}";
    var cached = await _cache.GetAsync<Category>(cacheKey, ct);
    if (cached is not null)
    {
      return CatalogResult<Category>.Ok(cached);
    }

    var category = await _db.Categories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == categoryId, ct);
    if (category is not null)
    {
      await _cache.SetAsync(cacheKey, category, ct);
    }

    return category is null
      ? CatalogResult<Category>.Fail(CatalogFailure.NotFound, "Category not found.")
      : CatalogResult<Category>.Ok(category);
  }

  public async Task<PagedCatalogResult<Explore>> ListExploresAsync(ExploreListQuery query, CancellationToken ct = default)
  {
    var page = Math.Max(1, query.Page);
    var pageSize = Math.Clamp(query.PageSize, 1, 100);
    var version = await _cache.GetVersionAsync(ExploresScope, ct);
    var cacheKey = $"catalog:explores:list:v{version}:category={query.CategoryId?.ToString("D") ?? "all"}:search={Normalize(query.Search)}:page={page}:size={pageSize}";
    var cached = await _cache.GetAsync<PagedCatalogResult<Explore>>(cacheKey, ct);
    if (cached is not null)
    {
      return cached;
    }

    var explores = _db.Explores.AsNoTracking().AsQueryable();
    if (query.CategoryId.HasValue)
    {
      explores = explores.Where(x => x.CategoryId == query.CategoryId.Value);
    }

    if (!string.IsNullOrWhiteSpace(query.Search))
    {
      var term = query.Search.Trim().ToLower();
      explores = explores.Where(x => x.Title.ToLower().Contains(term) || x.Description.ToLower().Contains(term));
    }

    var totalCount = await explores.CountAsync(ct);
    var items = await explores
      .OrderByDescending(x => x.CreatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .ToListAsync(ct);

    var result = new PagedCatalogResult<Explore>(items, totalCount, page, pageSize);
    await _cache.SetAsync(cacheKey, result, ct);
    return result;
  }

  public async Task<CatalogResult<Explore>> GetExploreByIdAsync(Guid exploreId, CancellationToken ct = default)
  {
    var version = await _cache.GetVersionAsync(ExploresScope, ct);
    var cacheKey = $"catalog:explores:get:v{version}:{exploreId:D}";
    var cached = await _cache.GetAsync<Explore>(cacheKey, ct);
    if (cached is not null)
    {
      return CatalogResult<Explore>.Ok(cached);
    }

    var explore = await _db.Explores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == exploreId, ct);
    if (explore is not null)
    {
      await _cache.SetAsync(cacheKey, explore, ct);
    }

    return explore is null
      ? CatalogResult<Explore>.Fail(CatalogFailure.NotFound, "Explore item not found.")
      : CatalogResult<Explore>.Ok(explore);
  }

  public async Task SeedDefaultCatalogIfMissingAsync(CancellationToken ct = default)
  {
    if (await _db.Categories.AnyAsync(ct) || await _db.Explores.AnyAsync(ct))
    {
      return;
    }

    var now = DateTimeOffset.UtcNow;
    var categories = SeedCatalog
      .Select(x => new Category
      {
        Name = x.Name,
        Description = x.Description,
        CreatedAtUtc = now
      })
      .ToList();

    await _db.Categories.AddRangeAsync(categories, ct);
    await _db.SaveChangesAsync(ct);

    var explores = new List<Explore>(capacity: 1200);

    for (var i = 0; i < SeedCatalog.Length; i++)
    {
      var seed = SeedCatalog[i];
      var category = categories[i];

      for (var n = 1; n <= 100; n++)
      {
        var keyword = seed.Keywords[(n - 1) % seed.Keywords.Length];
        var domain = seed.Domains[(n - 1) % seed.Domains.Length];
        var unit = ((n - 1) % 12) + 1;
        var title = $"{seed.Name} {keyword} study resource {n}";
        var slug = string.Join('-', title.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        explores.Add(new Explore
        {
          Title = title,
          Description = $"Curated {seed.Name.ToLowerInvariant()} material focused on {keyword}, unit {unit}, exam prep, revision, and assignment support.",
          Copyright = domain,
          Url = $"https://{domain}/{seed.Name.ToLowerInvariant().Replace(' ', '-')}/{slug}",
          CategoryId = category.Id,
          Downloads = 50 + ((i + 1) * n) % 4000,
          CreatedAtUtc = now.AddMinutes(-n),
          UpdatedAtUtc = now.AddMinutes(-n)
        });
      }
    }

    await _db.Explores.AddRangeAsync(explores, ct);
    await _db.SaveChangesAsync(ct);
  }

  private static string Normalize(string? value)
    => string.IsNullOrWhiteSpace(value) ? "all" : value.Trim().ToLowerInvariant();
}
