using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Core.Domain.Entities;
using Core.Domain.Entities.Reports;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Reports;
using Core.Infrastructure.Persistence.Ai;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Reports;

public sealed class ReportService(
  AppDbContext db,
  ChatProviderRouter chatProviderRouter,
  WebSearchService webSearchService,
  UrlTextExtractionService urlTextExtractionService,
  PdfTextExtractionService pdfTextExtractionService,
  ReportOptions reportOptions,
  AiOptions aiOptions,
  ActivityLogService activityLogService,
  ILogger<ReportService> logger)
{
  private readonly AppDbContext _db = db;
  private readonly ChatProviderRouter _chatProviderRouter = chatProviderRouter;
  private readonly WebSearchService _webSearchService = webSearchService;
  private readonly UrlTextExtractionService _urlTextExtractionService = urlTextExtractionService;
  private readonly PdfTextExtractionService _pdfTextExtractionService = pdfTextExtractionService;
  private readonly ReportOptions _reportOptions = reportOptions;
  private readonly AiOptions _aiOptions = aiOptions;
  private readonly ActivityLogService _activityLogService = activityLogService;
  private readonly ILogger<ReportService> _logger = logger;
  private static readonly Regex CitationRegex = new(@"\[(\d+)\]", RegexOptions.Compiled);

  public sealed record ReportChart(
    string Type,
    string Title,
    string XLabel,
    string YLabel,
    IReadOnlyList<string> Labels,
    IReadOnlyList<ReportChartSeries> Series);

  public sealed record ReportChartSeries(string Label, IReadOnlyList<double> Data);

  public sealed record ReportValidation(int Score, bool IsValid, IReadOnlyList<string> Notes, IReadOnlyList<string> RedFlags);

  public sealed record ReportSourceDto(
    string SourceType,
    string Title,
    string Url,
    Guid? LibraryItemId);

  public sealed record CreateReportResult(
    Guid ReportId,
    int Version,
    Guid? NoteId,
    string Title,
    string Markdown,
    IReadOnlyList<ReportSourceDto> Sources,
    IReadOnlyList<ReportChart> Charts,
    ReportValidation? Validation);

  public sealed record GetReportResult(
    Guid ReportId,
    int Version,
    Guid? NoteId,
    string Title,
    string Prompt,
    string Status,
    string Markdown,
    IReadOnlyList<ReportSourceDto> Sources,
    IReadOnlyList<ReportChart> Charts,
    ReportValidation? Validation,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

  public sealed record CreateReportRequest(
    Guid ProjectId,
    string Topic,
    string? Instructions,
    string? Objective,
    string? ReportType,
    string? Level,
    IReadOnlyList<string>? Sections,
    string? Context,
    string? Tone,
    string? Depth,
    bool IncludeRecommendations,
    bool IncludeReferences,
    int? MaxWords,
    bool StrictCompletion,
    string? CitationMode,
    bool AvoidRepetition,
    string? AiTier,
    string? SourcePolicy,
    IReadOnlyList<string>? PreferredDomains,
    IReadOnlyList<string>? RestrictedDomains,
    Guid? LibraryItemId,
    IReadOnlyList<string>? Urls,
    bool IncludeWeb);

  public sealed record EditReportRequest(
    Guid ProjectId,
    Guid ReportId,
    string Instruction);

  private sealed record NormalizedReportProfile(
    string Topic,
    string Objective,
    string ReportType,
    string Level,
    IReadOnlyList<string> Sections,
    string Context,
    string Tone,
    string Depth,
    bool IncludeRecommendations,
    bool IncludeReferences,
    int TargetWords,
    bool StrictCompletion,
    string CitationMode,
    bool AvoidRepetition,
    string AiTier,
    string SourcePolicy,
    IReadOnlyList<string> PreferredDomains,
    IReadOnlyList<string> RestrictedDomains,
    string FreeformInstructions);

  public async Task<(bool Success, string Message, CreateReportResult? Data)> CreateAsync(
    CurrentUser actor,
    CreateReportRequest request,
    CancellationToken ct = default)
  {
    try
    {
      var profile = NormalizeProfile(request);
      var project = await _db.ProjectItems.AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == request.ProjectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
      if (project is null)
      {
        return (false, "Project not found.", null);
      }

      var report = new ReportDocument
      {
        OwnerUserId = actor.UserId,
        ProjectId = request.ProjectId,
        Title = string.IsNullOrWhiteSpace(request.Topic) ? "Untitled report" : request.Topic.Trim(),
        Prompt = BuildPromptForStorage(request, profile),
        Status = ReportStatuses.Draft,
        CreatedAtUtc = DateTimeOffset.UtcNow,
        UpdatedAtUtc = DateTimeOffset.UtcNow
      };

      await _db.ReportDocuments.AddAsync(report, ct);
      await _db.SaveChangesAsync(ct);

      var sources = await GatherSourcesAsync(actor, report.Id, request, profile, ct);
      var minSourcesRequired = ResolveMinimumSourcesRequired(profile, request);
      if (sources.Count < minSourcesRequired)
      {
        report.Status = ReportStatuses.Failed;
        report.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (false,
          $"Not enough usable sources found for a grounded report. Need at least {minSourcesRequired} solid sources. " +
          "Add a project library item, provide 1-2 source URLs, or ensure web access is available.",
          null);
      }

      var generation = await GenerateReportAsync(report.Title, profile, sources, ct);
      if (generation is null || string.IsNullOrWhiteSpace(generation.Markdown))
      {
        report.Status = ReportStatuses.Failed;
        report.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (false, "Failed to generate report.", null);
      }

      var note = await CreateOrUpdateProjectNoteAsync(actor, report, generation.Markdown, ct);
      if (note is null)
      {
        report.Status = ReportStatuses.Failed;
        report.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (false, "Failed to save generated note for this report.", null);
      }

      var version = new ReportVersion
      {
        ReportId = report.Id,
        OwnerUserId = actor.UserId,
        Version = 1,
        ContentMarkdown = generation.Markdown,
        ChartsJson = JsonSerializer.Serialize(generation.Charts),
        ValidationJson = generation.Validation is null ? "{}" : JsonSerializer.Serialize(generation.Validation),
        CreatedAtUtc = DateTimeOffset.UtcNow
      };

      await _db.ReportVersions.AddAsync(version, ct);
      report.Status = ReportStatuses.Ready;
      report.UpdatedAtUtc = DateTimeOffset.UtcNow;
      await _db.SaveChangesAsync(ct);

      await _activityLogService.LogAsync(
        actor.UserId,
        "report-created",
        "Created report",
        report.Title,
        report.ProjectId,
        note.Id,
        ct: ct);

      return (true, "OK", new CreateReportResult(
        report.Id,
        1,
        note.Id,
        report.Title,
        generation.Markdown,
        sources.Select(ToSourceDto).ToList(),
        generation.Charts,
        generation.Validation));
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to create report for user {userId}", actor.UserId);
      return (false, "Failed to create report.", null);
    }
  }

  public async Task<(bool Success, string Message, GetReportResult? Data)> GetAsync(
    CurrentUser actor,
    Guid projectId,
    Guid reportId,
    CancellationToken ct = default)
  {
    try
    {
      var report = await _db.ReportDocuments.AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == reportId && x.ProjectId == projectId && x.OwnerUserId == actor.UserId, ct);
      if (report is null)
      {
        return (false, "Report not found.", null);
      }

      var latest = await _db.ReportVersions.AsNoTracking()
        .Where(x => x.ReportId == reportId && x.OwnerUserId == actor.UserId)
        .OrderByDescending(x => x.Version)
        .FirstOrDefaultAsync(ct);
      if (latest is null)
      {
        return (false, "Report has no versions yet.", null);
      }

      var sources = await _db.ReportSources.AsNoTracking()
        .Where(x => x.ReportId == reportId && x.OwnerUserId == actor.UserId)
        .OrderBy(x => x.CreatedAtUtc)
        .ToListAsync(ct);

      var charts = TryDeserialize<List<ReportChart>>(latest.ChartsJson) ?? new List<ReportChart>();
      var validation = TryDeserialize<ReportValidation>(latest.ValidationJson);
      var note = await FindProjectNoteAsync(actor.UserId, report.ProjectId, report.Id, ct);

      return (true, "OK", new GetReportResult(
        report.Id,
        latest.Version,
        note?.Id,
        report.Title,
        report.Prompt,
        report.Status,
        latest.ContentMarkdown,
        sources.Select(ToSourceDto).ToList(),
        charts,
        validation,
        report.CreatedAtUtc,
        report.UpdatedAtUtc));
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to get report {reportId}", reportId);
      return (false, "Failed to load report.", null);
    }
  }

  public async Task<(bool Success, string Message, CreateReportResult? Data)> EditAsync(
    CurrentUser actor,
    EditReportRequest request,
    CancellationToken ct = default)
  {
    try
    {
      var report = await _db.ReportDocuments
        .SingleOrDefaultAsync(x => x.Id == request.ReportId && x.ProjectId == request.ProjectId && x.OwnerUserId == actor.UserId, ct);
      if (report is null)
      {
        return (false, "Report not found.", null);
      }

      var latest = await _db.ReportVersions.AsNoTracking()
        .Where(x => x.ReportId == request.ReportId && x.OwnerUserId == actor.UserId)
        .OrderByDescending(x => x.Version)
        .FirstOrDefaultAsync(ct);
      if (latest is null)
      {
        return (false, "Report has no versions yet.", null);
      }

      var sources = await _db.ReportSources.AsNoTracking()
        .Where(x => x.ReportId == request.ReportId && x.OwnerUserId == actor.UserId)
        .OrderBy(x => x.CreatedAtUtc)
        .ToListAsync(ct);

      var edit = await EditReportInternalAsync(actor, report.Title, request.Instruction, latest.ContentMarkdown, sources, ct);
      if (edit is null || string.IsNullOrWhiteSpace(edit.Markdown))
      {
        return (false, "Failed to apply edit.", null);
      }

      var note = await CreateOrUpdateProjectNoteAsync(actor, report, edit.Markdown, ct);
      if (note is null)
      {
        return (false, "Failed to update generated note for this report.", null);
      }

      var nextVersion = (latest.Version <= 0 ? 1 : latest.Version) + 1;
      var version = new ReportVersion
      {
        ReportId = report.Id,
        OwnerUserId = actor.UserId,
        Version = nextVersion,
        ContentMarkdown = edit.Markdown,
        ChartsJson = JsonSerializer.Serialize(edit.Charts),
        ValidationJson = edit.Validation is null ? "{}" : JsonSerializer.Serialize(edit.Validation),
        CreatedAtUtc = DateTimeOffset.UtcNow
      };

      await _db.ReportVersions.AddAsync(version, ct);
      report.UpdatedAtUtc = DateTimeOffset.UtcNow;
      report.Status = ReportStatuses.Ready;
      await _db.SaveChangesAsync(ct);

      await _activityLogService.LogAsync(
        actor.UserId,
        "report-updated",
        "Updated report",
        report.Title,
        report.ProjectId,
        note.Id,
        ct: ct);

      return (true, "OK", new CreateReportResult(
        report.Id,
        nextVersion,
        note.Id,
        report.Title,
        edit.Markdown,
        sources.Select(ToSourceDto).ToList(),
        edit.Charts,
        edit.Validation));
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to edit report");
      return (false, "Failed to apply edit.", null);
    }
  }

  private static string BuildPromptForStorage(CreateReportRequest request, NormalizedReportProfile profile)
    => JsonSerializer.Serialize(new
    {
      topic = request.Topic?.Trim() ?? string.Empty,
      includeWeb = request.IncludeWeb,
      objective = profile.Objective,
      reportType = profile.ReportType,
      level = profile.Level,
      sections = profile.Sections,
      context = profile.Context,
      tone = profile.Tone,
      depth = profile.Depth,
      includeRecommendations = profile.IncludeRecommendations,
      includeReferences = profile.IncludeReferences,
      maxWords = profile.TargetWords,
      strictCompletion = profile.StrictCompletion,
      citationMode = profile.CitationMode,
      avoidRepetition = profile.AvoidRepetition,
      aiTier = profile.AiTier,
      sourcePolicy = profile.SourcePolicy,
      preferredDomains = profile.PreferredDomains,
      restrictedDomains = profile.RestrictedDomains,
      instructions = profile.FreeformInstructions
    });

  private static NormalizedReportProfile NormalizeProfile(CreateReportRequest request)
  {
    var inferenceText = string.Join(" ", new[]
    {
      request.Topic,
      request.Objective,
      request.Instructions,
      request.Context
    }.Where(x => !string.IsNullOrWhiteSpace(x)));

    var reportType = NormalizeChoice(request.ReportType, InferReportType(inferenceText));
    var level = NormalizeChoice(request.Level, InferLevel(inferenceText));
    var tone = NormalizeChoice(request.Tone, "formal");
    var depth = NormalizeChoice(request.Depth, InferDepth(inferenceText, reportType));
    var citationMode = NormalizeChoice(request.CitationMode, InferCitationMode(inferenceText, reportType));
    var aiTier = NormalizeChoice(request.AiTier, string.IsNullOrWhiteSpace(request.AiTier) ? "local-basic" : request.AiTier);
    var sourcePolicy = NormalizeChoice(request.SourcePolicy, InferSourcePolicy(request));
    var sections = (request.Sections ?? Array.Empty<string>())
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Select(x => x.Trim())
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();
    if (sections.Count == 0)
    {
      sections = InferSections(reportType, inferenceText);
    }
    var preferredDomains = (request.PreferredDomains ?? Array.Empty<string>())
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Select(x => x.Trim())
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();
    var restrictedDomains = (request.RestrictedDomains ?? Array.Empty<string>())
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Select(x => x.Trim())
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();

    var includeRecommendations = request.IncludeRecommendations || ShouldIncludeRecommendations(inferenceText, reportType);
    var targetWords = Math.Clamp(request.MaxWords ?? ResolveDefaultWords(depth, reportType), 300, 5000);

    return new NormalizedReportProfile(
      request.Topic.Trim(),
      string.IsNullOrWhiteSpace(request.Objective) ? InferObjective(request.Topic, reportType, level) : request.Objective.Trim(),
      reportType,
      level,
      sections,
      request.Context?.Trim() ?? string.Empty,
      tone,
      depth,
      includeRecommendations,
      request.IncludeReferences,
      targetWords,
      request.StrictCompletion,
      citationMode,
      request.AvoidRepetition,
      aiTier,
      sourcePolicy,
      preferredDomains,
      restrictedDomains,
      request.Instructions?.Trim() ?? string.Empty);
  }

  private static string NormalizeChoice(string? value, string fallback)
    => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToLowerInvariant();

  private static int ResolveDefaultWords(string depth, string reportType)
  {
    var baseWords = depth switch
    {
      "summary" => 700,
      "basic" => 900,
      "detailed" => 1800,
      _ => 1200
    };
    return reportType switch
    {
      "literature-review" => baseWords + 300,
      "argumentative" => baseWords + 200,
      _ => baseWords
    };
  }

  private static string InferReportType(string input)
  {
    var text = input.ToLowerInvariant();
    if (text.Contains("literature review") || text.Contains("review of studies"))
    {
      return "literature-review";
    }
    if (text.Contains("argue") || text.Contains("debate") || text.Contains("should ") || text.Contains("persuade"))
    {
      return "argumentative";
    }
    if (text.Contains("case study"))
    {
      return "case-study";
    }
    if (text.Contains("experiment") || text.Contains("laboratory") || text.Contains("lab report"))
    {
      return "lab-report";
    }
    return "informational";
  }

  private static string InferLevel(string input)
  {
    var text = input.ToLowerInvariant();
    if (text.Contains("waec")) return "waec";
    if (text.Contains("jamb")) return "jamb";
    if (text.Contains("secondary")) return "secondary";
    if (text.Contains("university") || text.Contains("undergraduate")) return "undergraduate";
    return "general";
  }

  private static string InferDepth(string input, string reportType)
  {
    var text = input.ToLowerInvariant();
    if (text.Contains("detailed") || text.Contains("comprehensive") || reportType is "literature-review" or "argumentative")
    {
      return "detailed";
    }
    if (text.Contains("brief") || text.Contains("summary"))
    {
      return "summary";
    }
    return "standard";
  }

  private static string InferCitationMode(string input, string reportType)
  {
    var text = input.ToLowerInvariant();
    if (text.Contains("no citation") || text.Contains("without citation") || text.Contains("just explain"))
    {
      return "none";
    }
    if (reportType == "literature-review")
    {
      return "academic";
    }
    return "light";
  }

  private static string InferSourcePolicy(CreateReportRequest request)
  {
    if (request.LibraryItemId.HasValue && request.Urls?.Count > 0) return "mixed";
    if (request.LibraryItemId.HasValue) return request.IncludeWeb ? "mixed" : "library-only";
    if (request.Urls?.Count > 0) return request.IncludeWeb ? "mixed" : "urls-only";
    return request.IncludeWeb ? "web-only" : "mixed";
  }

  private int ResolveMinimumSourcesRequired(NormalizedReportProfile profile, CreateReportRequest request)
  {
    if (!profile.StrictCompletion)
    {
      return 1;
    }

    var inferredSimpleMode =
      string.IsNullOrWhiteSpace(request.Instructions) &&
      string.IsNullOrWhiteSpace(request.Context) &&
      (request.Sections?.Count ?? 0) == 0 &&
      !request.LibraryItemId.HasValue &&
      (request.Urls?.Count ?? 0) == 0 &&
      profile.SourcePolicy == "web-only";

    if (inferredSimpleMode)
    {
      return 2;
    }

    if (profile.CitationMode == "none")
    {
      return Math.Min(2, Math.Max(1, _reportOptions.MinSourcesRequired));
    }

    return Math.Max(1, _reportOptions.MinSourcesRequired);
  }

  private static List<string> InferSections(string reportType, string input)
  {
    var sections = reportType switch
    {
      "argumentative" => new List<string> { "Introduction", "Background", "Arguments", "Counterarguments", "Evaluation", "Conclusion" },
      "literature-review" => new List<string> { "Introduction", "Overview of Sources", "Themes and Patterns", "Gaps and Limitations", "Conclusion" },
      "lab-report" => new List<string> { "Introduction", "Method", "Observations", "Discussion", "Conclusion" },
      "case-study" => new List<string> { "Introduction", "Context", "Analysis", "Findings", "Conclusion" },
      _ => new List<string> { "Introduction", "Overview", "Key Points", "Analysis", "Conclusion" }
    };

    var text = input.ToLowerInvariant();
    if (text.Contains("challenge") || text.Contains("problem"))
    {
      sections.Insert(Math.Min(sections.Count - 1, 3), "Challenges");
    }
    if (text.Contains("impact"))
    {
      sections.Insert(Math.Min(sections.Count - 1, 3), "Impact");
    }
    return sections.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
  }

  private static bool ShouldIncludeRecommendations(string input, string reportType)
  {
    var text = input.ToLowerInvariant();
    return reportType == "argumentative"
      || text.Contains("recommend")
      || text.Contains("solution")
      || text.Contains("improve")
      || text.Contains("way forward");
  }

  private static string InferObjective(string topic, string reportType, string level)
    => reportType switch
    {
      "argumentative" => $"Present a clear, well-supported argument about {topic} for {level} learners.",
      "literature-review" => $"Summarize and synthesize major source perspectives on {topic} for {level} learners.",
      "lab-report" => $"Explain the experiment or process related to {topic} in a structured way for {level} learners.",
      _ => $"Explain {topic} clearly and accurately for {level} learners."
    };

  private async Task<List<ReportSource>> GatherSourcesAsync(
    CurrentUser actor,
    Guid reportId,
    CreateReportRequest request,
    NormalizedReportProfile profile,
    CancellationToken ct)
  {
    var sources = new List<ReportSource>();
    var useLibrary = profile.SourcePolicy is "mixed" or "library-only";
    var useUrls = profile.SourcePolicy is "mixed" or "urls-only";
    var useWeb = request.IncludeWeb && (profile.SourcePolicy is "mixed" or "web-only");

    if (useLibrary && request.LibraryItemId.HasValue && request.LibraryItemId.Value != Guid.Empty)
    {
      var item = await _db.LibraryItems.AsNoTracking()
        .SingleOrDefaultAsync(x =>
          x.Id == request.LibraryItemId.Value &&
          x.OwnerUserId == actor.UserId &&
          x.ProjectId == request.ProjectId &&
          !x.IsDeleted, ct);

      if (item is not null)
      {
        // Require ingestion for docs/urls.
        var requiresReady = item.LibraryItemType is LibraryItemType.Docs or LibraryItemType.Url;
        if (!requiresReady || item.IngestionStatus == LibraryIngestionStatus.Ready)
        {
          var text = (item.Content ?? string.Empty).Trim();
          if (!string.IsNullOrWhiteSpace(text))
          {
            sources.Add(new ReportSource
            {
              ReportId = reportId,
              OwnerUserId = actor.UserId,
              SourceType = ReportSourceTypes.Library,
              LibraryItemId = item.Id,
              Title = item.Title,
              Url = item.LibraryItemType == LibraryItemType.Url ? item.Url : item.DocsUrl,
              ExtractedText = Truncate(text, _reportOptions.MaxExtractCharsPerSource),
              CreatedAtUtc = DateTimeOffset.UtcNow
            });
          }
        }
      }
    }

    // User-provided URLs (optional)
    var urls = useUrls
      ? (request.Urls ?? Array.Empty<string>())
      .Where(u => !string.IsNullOrWhiteSpace(u))
      .Select(u => u.Trim())
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .Take(Math.Max(0, _reportOptions.MaxUserUrls))
      .Where(url => !IsRestrictedDomain(url, profile.RestrictedDomains))
      .ToList()
      : new List<string>();

    foreach (var url in urls)
    {
      var extracted = await TryExtractUrlOrPdfAsync(url, ct);
      if (extracted is null)
      {
        continue;
      }

      sources.Add(new ReportSource
      {
        ReportId = reportId,
        OwnerUserId = actor.UserId,
        SourceType = ReportSourceTypes.Url,
        LibraryItemId = null,
        Title = extracted.Title,
        Url = extracted.Url,
        ExtractedText = Truncate(extracted.Text, _reportOptions.MaxExtractCharsPerSource),
        CreatedAtUtc = DateTimeOffset.UtcNow
      });
    }

    if (useWeb)
    {
      // Keep the query short. Passing full instructions often produces poor/no search results.
      var topic = (request.Topic ?? string.Empty).Trim();
      var hint = BuildSearchHint(profile);
      if (hint.Length > 120) hint = hint[..120];
      var queryVariants = BuildWebQueries(topic, hint, profile);
      var mergedWebResults = new List<WebSearchResult>();
      foreach (var candidateQuery in queryVariants)
      {
        var searchBatch = await _webSearchService.SearchAsync(candidateQuery, Math.Max(_reportOptions.MaxWebSources * 2, 8), ct);
        mergedWebResults.AddRange(searchBatch);
      }

      var picked = PreferDomains(
          mergedWebResults
            .Where(x => !IsRestrictedDomain(x.Url, profile.RestrictedDomains))
            .GroupBy(x => (x.Url ?? string.Empty).Trim().ToLowerInvariant())
            .Select(g => g.First()),
          ResolvePreferredDomainsCsv(profile))
        .Take(Math.Max(_reportOptions.MaxWebSources, _reportOptions.MinSourcesRequired))
        .ToList();

      foreach (var r in picked)
      {
        var extracted = await TryExtractUrlOrPdfAsync(r.Url, ct);
        if (extracted is null)
        {
          var snippet = NormalizeSearchSnippet(r.Snippet, r.Title);
          if (snippet.Length < 80)
          {
            _logger.LogDebug("Report web source extraction failed with insufficient snippet fallback. url={url}", r.Url);
            continue;
          }

          sources.Add(new ReportSource
          {
            ReportId = reportId,
            OwnerUserId = actor.UserId,
            SourceType = ReportSourceTypes.Web,
            Title = string.IsNullOrWhiteSpace(r.Title) ? "Web result" : r.Title,
            Url = r.Url,
            ExtractedText = Truncate(snippet, Math.Min(_reportOptions.MaxExtractCharsPerSource, 1000)),
            CreatedAtUtc = DateTimeOffset.UtcNow
          });
          continue;
        }

        sources.Add(new ReportSource
        {
          ReportId = reportId,
          OwnerUserId = actor.UserId,
          SourceType = ReportSourceTypes.Web,
          Title = string.IsNullOrWhiteSpace(extracted.Title) ? r.Title : extracted.Title,
          Url = extracted.Url,
          ExtractedText = Truncate(extracted.Text, _reportOptions.MaxExtractCharsPerSource),
          CreatedAtUtc = DateTimeOffset.UtcNow
        });
      }
    }

    // Deduplicate by URL+type.
    sources = sources
      .GroupBy(x => (x.SourceType.ToLowerInvariant(), (x.Url ?? string.Empty).ToLowerInvariant(), x.LibraryItemId))
      .Select(g => g.OrderByDescending(x => x.ExtractedText?.Length ?? 0).First())
      .ToList();

    // Enforce combined size cap for prompt safety.
    var total = 0;
    foreach (var s in sources)
    {
      var remaining = _reportOptions.MaxCombinedSourceChars - total;
      if (remaining <= 0)
      {
        s.ExtractedText = string.Empty;
        continue;
      }

      if (s.ExtractedText.Length > remaining)
      {
        s.ExtractedText = s.ExtractedText[..remaining];
      }

      total += s.ExtractedText.Length;
    }

    await _db.ReportSources.AddRangeAsync(sources, ct);
    await _db.SaveChangesAsync(ct);

    var usableSources = sources.Where(x => !string.IsNullOrWhiteSpace(x.ExtractedText)).ToList();
    _logger.LogInformation(
      "Report source gathering completed. reportId={reportId} total={total} usable={usable} library={library} url={url} web={web}",
      reportId,
      sources.Count,
      usableSources.Count,
      usableSources.Count(x => x.SourceType == ReportSourceTypes.Library),
      usableSources.Count(x => x.SourceType == ReportSourceTypes.Url),
      usableSources.Count(x => x.SourceType == ReportSourceTypes.Web));
    return usableSources;
  }

  private sealed record ExtractedUrl(string Title, string Url, string Text);

  private async Task<ExtractedUrl?> TryExtractUrlOrPdfAsync(string url, CancellationToken ct)
  {
    try
    {
      var probe = await _urlTextExtractionService.ProbeAsync(url, ct);
      if (!probe.Success)
      {
        return null;
      }

      var mediaType = probe.MediaType ?? string.Empty;
      if (mediaType.Contains("pdf", StringComparison.OrdinalIgnoreCase) ||
          url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
      {
        // Keep this cap lower than ingestion to control cost/latency.
        var maxBytes = Math.Min(_aiOptions.MaxFileSizeBytes, 10 * 1024 * 1024);
        var pdf = await _pdfTextExtractionService.ExtractAsync(url, maxBytes, ct);
        var text = (pdf.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
          return null;
        }

        return new ExtractedUrl(probe.FileName ?? "PDF", url, text);
      }

      var extracted = await _urlTextExtractionService.ExtractAsync(url, ct);
      if (!string.IsNullOrWhiteSpace(extracted.Error))
      {
        return null;
      }

      var txt = (extracted.Text ?? string.Empty).Trim();
      if (string.IsNullOrWhiteSpace(txt))
      {
        return null;
      }

      return new ExtractedUrl(probe.FileName ?? "Web page", url, txt);
    }
    catch
    {
      return null;
    }
  }

  private sealed record GenerationResult(string Markdown, List<ReportChart> Charts, ReportValidation? Validation);

  private async Task<GenerationResult?> GenerateReportAsync(
    string title,
    NormalizedReportProfile profile,
    IReadOnlyList<ReportSource> sources,
    CancellationToken ct)
  {
    var citationRequirement = profile.CitationMode switch
    {
      "none" => "Use citations sparingly only where absolutely required, and do not force them into every section.",
      "light" => "Cite sourced factual claims, statistics, and historical facts, but keep explanatory sections readable.",
      _ => "Use academic-style inline citations for sourced claims throughout the report."
    };

    var systemPrompt =
      "You are an academic writing assistant.\n" +
      "You write long-form, academically grounded reports for students.\n" +
      "The report must feel complete, deliberate, and substantial rather than minimal.\n" +
      "Infer an appropriate academic structure from the topic, objective, report type, and requested sections.\n" +
      "Always include a meaningful overview or introduction, well-developed body sections, and a conclusion unless the requested structure explicitly overrides that.\n" +
      "Each major section should contain real explanatory depth, not single-sentence filler.\n" +
      "Use clear topic-specific subheadings where appropriate.\n" +
      $"{citationRequirement}\n" +
      "Do not make claims that are unsupported by the sources.\n" +
      "Return ONLY valid JSON object with keys: title, markdown, charts.\n" +
      "markdown must be GitHub-flavored markdown.\n" +
      "Do NOT invent sources: only cite from the provided sources list.\n" +
      (profile.IncludeReferences ? "Do not include a references section; the server will append it.\n" : "Do not include a references section.\n") +
      "If a chart would help, include it in charts; else charts=[]\n" +
      "charts schema: [{type,title,xLabel,yLabel,labels:[..],series:[{label,data:[..]}]}].\n" +
      $"Aim for approximately {Math.Max(300, profile.TargetWords - 150)}-{profile.TargetWords + 150} words unless the user's instructions clearly require something shorter.\n" +
      $"Hard length cap: markdown must be <= {_reportOptions.MaxReportMarkdownChars} characters.\n";

    var userPrompt = BuildGenerationUserPrompt(title, profile, sources);

    var tier = string.IsNullOrWhiteSpace(profile.AiTier) ? _reportOptions.DefaultTier.Trim() : profile.AiTier;
    if (!_chatProviderRouter.TryGetProvider(tier, out var provider))
    {
      throw new InvalidOperationException($"Report tier '{tier}' is not configured.");
    }

    var maxAttempts = Math.Max(1, _reportOptions.GenerationMaxAttempts);
    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
      var attemptUserPrompt = attempt == 1
        ? userPrompt
        : userPrompt + "\n\nRevision requirements:\n" +
          $"- Previous attempt did not meet quality rules.\n" +
          $"- Use at least {ResolveCitationMinimum(profile, sources.Count)} distinct source citations when citations are enabled.\n" +
          $"- Make the report more detailed, better developed, and more comprehensive.\n" +
          $"- Ensure the report body is substantial and clearly grounded in multiple sources.\n";

      var json = await _chatProviderRouter.ChatJsonAsync(provider, systemPrompt, attemptUserPrompt, ct);
      var parsed = TryParseReportJson(json);
      if (parsed is null)
      {
        if (LooksLikeJsonPayload(json))
        {
          continue;
        }

        var fallbackMarkdown = FinalizeMarkdown(json.Trim(), sources, profile.IncludeReferences);
        fallbackMarkdown = Truncate(fallbackMarkdown, _reportOptions.MaxReportMarkdownChars);
        if (!PassesQualityChecks(fallbackMarkdown, sources, profile, out _))
        {
          continue;
        }

        var fallbackValidation = await TryValidateAsync(fallbackMarkdown, sources, ct);
        return new GenerationResult(fallbackMarkdown, new List<ReportChart>(), fallbackValidation);
      }

      var markdown = FinalizeMarkdown(parsed.Markdown ?? string.Empty, sources, profile.IncludeReferences);
      markdown = Truncate(markdown, _reportOptions.MaxReportMarkdownChars);
      if (string.IsNullOrWhiteSpace(markdown))
      {
        continue;
      }

      if (!PassesQualityChecks(markdown, sources, profile, out _))
      {
        continue;
      }

      var charts = parsed.Charts ?? new List<ReportChart>();
      var validationResult = await TryValidateAsync(markdown, sources, ct);
      return new GenerationResult(markdown, charts, validationResult);
    }

    return null;
  }

  private async Task<GenerationResult?> EditReportInternalAsync(
    CurrentUser actor,
    string title,
    string instruction,
    string currentMarkdown,
    IReadOnlyList<ReportSource> sources,
    CancellationToken ct)
  {
    var systemPrompt =
      "You are an academic editor.\n" +
      "You receive an existing report markdown and an edit instruction.\n" +
      "Apply the instruction while keeping academic tone, detailed explanations, and grounded citations.\n" +
      "Preserve the strongest parts of the existing report while improving weak sections instead of compressing them.\n" +
      "Return ONLY valid JSON object with keys: markdown, charts.\n" +
      "Do NOT invent sources; only cite from provided sources list.\n" +
      "Do not include a references section; the server will append it.\n" +
      $"Hard length cap: markdown must be <= {_reportOptions.MaxReportMarkdownChars} characters.\n";

    var userPrompt =
      $"Title: {title}\n" +
      $"Edit instruction: {instruction}\n\n" +
      "Sources (cite as [n] matching this list):\n" +
      BuildSourcesListText(sources) + "\n\n" +
      "Current report markdown:\n" +
      currentMarkdown;

    var tier = string.IsNullOrWhiteSpace(_reportOptions.DefaultTier) ? "local-basic" : _reportOptions.DefaultTier.Trim();
    if (!_chatProviderRouter.TryGetProvider(tier, out var provider))
    {
      throw new InvalidOperationException($"Report tier '{tier}' is not configured.");
    }

    var editProfile = new NormalizedReportProfile(
      title,
      string.Empty,
      "informational",
      "general",
      Array.Empty<string>(),
      string.Empty,
      "formal",
      "standard",
      false,
      true,
      ResolveDefaultWords("standard", "informational"),
      true,
      "light",
      true,
      tier,
      "mixed",
      Array.Empty<string>(),
      Array.Empty<string>(),
      instruction);

    var maxAttempts = Math.Max(1, _reportOptions.GenerationMaxAttempts);
    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
      var attemptUserPrompt = attempt == 1
        ? userPrompt
        : userPrompt + "\n\nRevision requirements:\n" +
          $"- Expand weak sections instead of shortening them.\n" +
          $"- Keep or improve grounding by using at least {_reportOptions.MinDistinctCitationsRequired} distinct source citations.\n" +
          $"- Make the explanation more detailed and academically useful.\n";

      var json = await _chatProviderRouter.ChatJsonAsync(provider, systemPrompt, attemptUserPrompt, ct);
      var parsed = TryParseReportJson(json);
      if (parsed is null)
      {
        if (LooksLikeJsonPayload(json))
        {
          continue;
        }

        var fallbackMarkdown = FinalizeMarkdown(json.Trim(), sources, editProfile.IncludeReferences);
        fallbackMarkdown = Truncate(fallbackMarkdown, _reportOptions.MaxReportMarkdownChars);
        if (!PassesQualityChecks(fallbackMarkdown, sources, editProfile, out _))
        {
          continue;
        }

        var fallbackValidation = await TryValidateAsync(fallbackMarkdown, sources, ct);
        return new GenerationResult(fallbackMarkdown, new List<ReportChart>(), fallbackValidation);
      }

      var markdown = FinalizeMarkdown(parsed.Markdown ?? string.Empty, sources, editProfile.IncludeReferences);
      markdown = Truncate(markdown, _reportOptions.MaxReportMarkdownChars);
      if (!PassesQualityChecks(markdown, sources, editProfile, out _))
      {
        continue;
      }

      var charts = parsed.Charts ?? new List<ReportChart>();
      var validationResult = await TryValidateAsync(markdown, sources, ct);
      return new GenerationResult(markdown, charts, validationResult);
    }

    return null;
  }

  private async Task<ReportValidation?> TryValidateAsync(
    string markdown,
    IReadOnlyList<ReportSource> sources,
    CancellationToken ct)
  {
    if (!_reportOptions.ValidationEnabled)
    {
      return null;
    }

    var tier = _reportOptions.ValidationTier?.Trim();
    if (string.IsNullOrWhiteSpace(tier) || !_chatProviderRouter.TryGetProvider(tier, out var provider))
    {
      return null;
    }

    var systemPrompt =
      "You are a strict academic validator.\n" +
      "Rate the legitimacy and grounding of the report based on the provided sources.\n" +
      "Return ONLY valid JSON object: {score:int(0-100), isValid:bool, notes:[string], redFlags:[string]}.\n";

    var userPrompt =
      "Sources:\n" +
      BuildSourcesListText(sources) + "\n\n" +
      "Report markdown:\n" +
      Truncate(markdown, 18_000);

    var json = await _chatProviderRouter.ChatJsonAsync(provider, systemPrompt, userPrompt, ct);
    try
    {
      using var doc = JsonDocument.Parse(ExtractFirstJsonObject(json));
      var score = doc.RootElement.TryGetProperty("score", out var s) ? s.GetInt32() : 0;
      var isValid = doc.RootElement.TryGetProperty("isValid", out var v) && v.ValueKind == JsonValueKind.True;
      var notes = ReadStringArray(doc.RootElement, "notes");
      var redFlags = ReadStringArray(doc.RootElement, "redFlags");
      return new ReportValidation(Math.Clamp(score, 0, 100), isValid, notes, redFlags);
    }
    catch
    {
      return null;
    }
  }

  private sealed record ReportJson(string? Title, string? Markdown, List<ReportChart>? Charts);

  private static ReportJson? TryParseReportJson(string input)
  {
    if (string.IsNullOrWhiteSpace(input))
    {
      return null;
    }

    try
    {
      var json = ExtractFirstJsonObject(input);
      return JsonSerializer.Deserialize<ReportJson>(json, new JsonSerializerOptions
      {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true
      });
    }
    catch
    {
      return TryParseLooseReportJson(input);
    }
  }

  private static ReportJson? TryParseLooseReportJson(string input)
  {
    if (string.IsNullOrWhiteSpace(input))
    {
      return null;
    }

    var markdown = ExtractJsonStringProperty(input, "markdown");
    if (string.IsNullOrWhiteSpace(markdown))
    {
      return null;
    }

    var title = ExtractJsonStringProperty(input, "title");
    return new ReportJson(title, markdown, new List<ReportChart>());
  }

  private static string BuildGenerationUserPrompt(string title, NormalizedReportProfile profile, IReadOnlyList<ReportSource> sources)
  {
    var sectionsText = profile.Sections.Count == 0
      ? "Choose the best section structure for this report type and level."
      : string.Join(", ", profile.Sections);

    return
      $"Topic/title: {title}\n" +
      $"Objective: {profile.Objective}\n" +
      $"Report type: {profile.ReportType}\n" +
      $"Level: {profile.Level}\n" +
      $"Tone: {profile.Tone}\n" +
      $"Depth: {profile.Depth}\n" +
      $"Target words: {profile.TargetWords}\n" +
      $"Sections: {sectionsText}\n" +
      $"Context: {profile.Context}\n" +
      $"Include recommendations: {profile.IncludeRecommendations}\n" +
      $"Include references: {profile.IncludeReferences}\n" +
      $"Citation mode: {profile.CitationMode}\n" +
      $"Avoid repetition: {profile.AvoidRepetition}\n" +
      $"Strict completion: {profile.StrictCompletion}\n" +
      $"Extra instructions: {profile.FreeformInstructions}\n\n" +
      "Sources (cite as [n] matching this list):\n" +
      BuildSourcesListText(sources) + "\n\n" +
      "Write a strong academic report for a student.\n" +
      "Start with a meaningful overview or introduction, then develop the argument in well-structured sections and sub-sections that fit the topic.\n" +
      "Explain ideas fully, compare where useful, and include concrete examples.\n" +
      "Avoid shallow lists, filler, and generic AI self-reference.\n" +
      "Use inline citations [n] throughout the body wherever factual claims or sourced explanations appear.\n" +
      "Use multiple sources across the report instead of leaning on a single source.\n";
  }

  private IEnumerable<string> BuildWebQueries(string topic, string hint, NormalizedReportProfile profile)
  {
    var queries = new List<string>();
    var cleanTopic = (topic ?? string.Empty).Trim();
    var cleanHint = (hint ?? string.Empty).Trim();

    if (!string.IsNullOrWhiteSpace(cleanTopic))
    {
      queries.Add(cleanTopic);
      queries.Add($"{cleanTopic} {profile.ReportType} {profile.Level}".Trim());
      queries.Add($"{cleanTopic} history overview");
      queries.Add($"{cleanTopic} impact explanation");
      queries.Add($"{cleanTopic} academic source");
    }

    if (!string.IsNullOrWhiteSpace(cleanHint))
    {
      var shortHint = cleanHint.Length > 80 ? cleanHint[..80] : cleanHint;
      queries.Add($"{cleanTopic} {shortHint}".Trim());
    }

    return queries
      .Where(x => !string.IsNullOrWhiteSpace(x))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .Take(5);
  }

  private static string BuildSourcesListText(IReadOnlyList<ReportSource> sources)
  {
    var lines = new List<string>();
    for (var i = 0; i < sources.Count; i++)
    {
      var s = sources[i];
      var idx = i + 1;
      var title = string.IsNullOrWhiteSpace(s.Title) ? "Source" : s.Title.Trim();
      var url = string.IsNullOrWhiteSpace(s.Url) ? "" : $" ({s.Url})";
      var snippet = string.IsNullOrWhiteSpace(s.ExtractedText) ? "" : Truncate(s.ExtractedText, 1800);
      lines.Add($"[{idx}] {title}{url}\nUse this source number exactly as [{idx}] when citing.\nExcerpt:\n{snippet}\n");
    }

    return string.Join("\n", lines);
  }

  private static string FinalizeMarkdown(string markdown, IReadOnlyList<ReportSource> sources, bool includeReferences)
  {
    var normalized = (markdown ?? string.Empty).Trim();
    if (string.IsNullOrWhiteSpace(normalized))
    {
      return string.Empty;
    }

    normalized = StripReferencesSection(normalized).Trim();
    if (!includeReferences)
    {
      return normalized;
    }

    var references = BuildReferencesMarkdown(sources);
    return string.IsNullOrWhiteSpace(references)
      ? normalized
      : $"{normalized}\n\n## References\n{references}";
  }

  private static string StripReferencesSection(string markdown)
  {
    var marker = "\n## References";
    var index = markdown.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
    if (index >= 0)
    {
      return markdown[..index];
    }

    marker = "\n# References";
    index = markdown.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
    return index >= 0 ? markdown[..index] : markdown;
  }

  private static string BuildReferencesMarkdown(IReadOnlyList<ReportSource> sources)
  {
    var lines = new List<string>();
    for (var i = 0; i < sources.Count; i++)
    {
      var source = sources[i];
      var title = string.IsNullOrWhiteSpace(source.Title) ? "Untitled source" : source.Title.Trim();
      var url = string.IsNullOrWhiteSpace(source.Url) ? "Library source" : source.Url.Trim();
      lines.Add($"{i + 1}. {title}. {url}");
    }

    return string.Join("\n", lines);
  }

  private bool PassesQualityChecks(string markdown, IReadOnlyList<ReportSource> sources, NormalizedReportProfile profile, out string reason)
  {
    reason = string.Empty;
    if (string.IsNullOrWhiteSpace(markdown))
    {
      reason = "empty-markdown";
      return false;
    }

    var minChars = profile.StrictCompletion
      ? Math.Max(1000, Math.Min(_reportOptions.MinReportMarkdownChars, profile.TargetWords * 4))
      : 1000;
    if (markdown.Length < minChars)
    {
      reason = "too-short";
      return false;
    }

    var citationMinimum = ResolveCitationMinimum(profile, sources.Count);
    var distinctCitations = CitationRegex.Matches(markdown)
      .Select(x => int.TryParse(x.Groups[1].Value, out var n) ? n : 0)
      .Where(n => n > 0 && n <= sources.Count)
      .Distinct()
      .Count();

    if (citationMinimum > 0 && distinctCitations < citationMinimum)
    {
      reason = "insufficient-citations";
      return false;
    }

    var headings = markdown.Split('\n').Count(x => x.TrimStart().StartsWith('#'));
    if (headings < 4)
    {
      reason = "insufficient-structure";
      return false;
    }

    return true;
  }

  private static int ResolveCitationMinimum(NormalizedReportProfile profile, int availableSources)
  {
    if (availableSources <= 0)
    {
      return 0;
    }

    return profile.CitationMode switch
    {
      "none" => 0,
      "light" => Math.Min(Math.Max(1, availableSources >= 2 ? 2 : 1), availableSources),
      _ => Math.Min(Math.Max(1, 3), availableSources)
    };
  }

  private static string BuildSearchHint(NormalizedReportProfile profile)
  {
    var parts = new[]
    {
      profile.Objective,
      profile.ReportType,
      profile.Level,
      profile.Context,
      profile.FreeformInstructions
    };

    return string.Join(" ", parts.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
  }

  private static string NormalizeSearchSnippet(string? snippet, string? title)
  {
    var text = string.IsNullOrWhiteSpace(snippet) ? title ?? string.Empty : snippet!;
    text = WebUtility.HtmlDecode(text).Trim();
    text = Regex.Replace(text, "\\s+", " ");
    return text;
  }

  private string ResolvePreferredDomainsCsv(NormalizedReportProfile profile)
  {
    if (profile.PreferredDomains.Count > 0)
    {
      return string.Join(",", profile.PreferredDomains);
    }

    return _reportOptions.PreferredDomainsCsv;
  }

  private static bool IsRestrictedDomain(string url, IReadOnlyList<string> restrictedDomains)
  {
    if (restrictedDomains.Count == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
    {
      return false;
    }

    var host = uri.Host.Trim().ToLowerInvariant();
    return restrictedDomains.Any(domain =>
    {
      var normalized = domain.Trim().ToLowerInvariant();
      return host == normalized || host.EndsWith("." + normalized, StringComparison.Ordinal);
    });
  }

  private static string BuildNoteTitle(Guid reportId, string reportTitle)
    => $"{reportTitle.Trim()} - Research Note ({reportId.ToString("N")[..8]})";

  private async Task<LibraryItem?> CreateOrUpdateProjectNoteAsync(
    CurrentUser actor,
    ReportDocument report,
    string markdown,
    CancellationToken ct)
  {
    var noteTitle = BuildNoteTitle(report.Id, report.Title);
    var note = await FindProjectNoteAsync(actor.UserId, report.ProjectId, report.Id, ct);
    var now = DateTimeOffset.UtcNow;

    if (note is null)
    {
      note = new LibraryItem
      {
        OwnerUserId = actor.UserId,
        ProjectId = report.ProjectId,
        Title = noteTitle,
        Content = markdown.Trim(),
        LibraryItemType = LibraryItemType.Note,
        IngestionStatus = LibraryIngestionStatus.Ready,
        ContentProcessedAtUtc = now,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
        IsDeleted = false
      };

      await _db.LibraryItems.AddAsync(note, ct);
    }
    else
    {
      note.Title = noteTitle;
      note.ProjectId = report.ProjectId;
      note.Content = markdown.Trim();
      note.IngestionStatus = LibraryIngestionStatus.Ready;
      note.ContentProcessedAtUtc = now;
      note.UpdatedAtUtc = now;
      _db.LibraryItems.Update(note);
    }

    await _db.SaveChangesAsync(ct);
    return note;
  }

  private async Task<LibraryItem?> FindProjectNoteAsync(Guid ownerUserId, Guid projectId, Guid reportId, CancellationToken ct)
  {
    var suffix = $"({reportId.ToString("N")[..8]})";
    return await _db.LibraryItems
      .SingleOrDefaultAsync(x =>
        x.OwnerUserId == ownerUserId &&
        x.ProjectId == projectId &&
        !x.IsDeleted &&
        x.LibraryItemType == LibraryItemType.Note &&
        x.Title.EndsWith(suffix), ct);
  }

  private static string Truncate(string value, int maxChars)
  {
    if (string.IsNullOrEmpty(value) || maxChars <= 0)
    {
      return string.Empty;
    }

    if (value.Length <= maxChars)
    {
      return value;
    }

    return value[..maxChars];
  }

  private static IEnumerable<WebSearchResult> PreferDomains(IEnumerable<WebSearchResult> results, string? preferredDomainsCsv)
  {
    var preferred = (preferredDomainsCsv ?? string.Empty)
      .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(x => x.Trim().ToLowerInvariant())
      .Where(x => x.Length > 0)
      .ToList();

    if (preferred.Count == 0)
    {
      return results;
    }

    static string HostOf(string url)
    {
      if (Uri.TryCreate(url, UriKind.Absolute, out var u))
      {
        return u.Host.ToLowerInvariant();
      }
      return string.Empty;
    }

    return results
      .OrderByDescending(r =>
      {
        var host = HostOf(r.Url);
        return preferred.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));
      });
  }

  private static ReportSourceDto ToSourceDto(ReportSource source)
    => new(source.SourceType, source.Title, source.Url, source.LibraryItemId);

  private static T? TryDeserialize<T>(string? json)
  {
    if (string.IsNullOrWhiteSpace(json))
    {
      return default;
    }

    try
    {
      return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
      {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true
      });
    }
    catch
    {
      return default;
    }
  }

  private static string ExtractFirstJsonObject(string input)
  {
    var trimmed = (input ?? string.Empty).Trim();
    if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
    {
      return trimmed;
    }

    var start = trimmed.IndexOf('{');
    var end = trimmed.LastIndexOf('}');
    if (start < 0 || end <= start)
    {
      throw new JsonException("No JSON object found.");
    }

    return trimmed[start..(end + 1)];
  }

  private static bool LooksLikeJsonPayload(string input)
  {
    var trimmed = (input ?? string.Empty).TrimStart();
    if (!trimmed.StartsWith('{'))
    {
      return false;
    }

    return trimmed.Contains("\"markdown\"", StringComparison.OrdinalIgnoreCase)
      || trimmed.Contains("\"title\"", StringComparison.OrdinalIgnoreCase)
      || trimmed.Contains("\"charts\"", StringComparison.OrdinalIgnoreCase);
  }

  private static string? ExtractJsonStringProperty(string input, string propertyName)
  {
    var pattern = $"\"{Regex.Escape(propertyName)}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"";
    var match = Regex.Match(input, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline);
    if (!match.Success)
    {
      return null;
    }

    try
    {
      return JsonSerializer.Deserialize<string>($"\"{match.Groups[1].Value}\"");
    }
    catch
    {
      return null;
    }
  }

  private static IReadOnlyList<string> ReadStringArray(JsonElement root, string property)
  {
    if (!root.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.Array)
    {
      return Array.Empty<string>();
    }

    var list = new List<string>();
    foreach (var x in el.EnumerateArray())
    {
      if (x.ValueKind == JsonValueKind.String)
      {
        var s = x.GetString();
        if (!string.IsNullOrWhiteSpace(s))
        {
          list.Add(s.Trim());
        }
      }
    }

    return list;
  }
}
