using Core.Domain.Entities;
using Core.Domain.Entities.Adaptive;
using Core.Infrastructure.Adaptive;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Persistence.Projects;
using Core.Infrastructure.Subscriptions;
using Core.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Persistence.Adaptive;

public sealed class AdaptiveProjectOrchestrationService(
  AppDbContext db,
  AdaptiveProgressEngine progressEngine,
  QuestionGenerationJobService questionJobs,
  AiChatService chatService,
  LibraryContentIngestionService ingestionService,
  ChatProviderRouter chatProviderRouter,
  SubscriptionService subscriptionService,
  ActivityLogService activityLogService,
  AiOptions aiOptions,
  AdaptiveLearningOptions adaptiveOptions)
{
  private readonly AppDbContext _db = db;
  private readonly AdaptiveProgressEngine _progressEngine = progressEngine;
  private readonly QuestionGenerationJobService _questionJobs = questionJobs;
  private readonly AiChatService _chatService = chatService;
  private readonly LibraryContentIngestionService _ingestionService = ingestionService;
  private readonly ChatProviderRouter _chatProviderRouter = chatProviderRouter;
  private readonly SubscriptionService _subscriptionService = subscriptionService;
  private readonly ActivityLogService _activityLogService = activityLogService;
  private readonly AiOptions _aiOptions = aiOptions;
  private readonly AdaptiveLearningOptions _adaptiveOptions = adaptiveOptions;

  public async Task<(bool Success, string Message, AdaptiveQuestionSubmissionResponse? Data)> SubmitAdaptiveQuestionJobAsync(
    CurrentUser actor,
    Guid projectId,
    AdaptiveQuestionRequest request,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var cooldown = TimeSpan.FromSeconds(Math.Max(0, _adaptiveOptions.QuestionGenerationCooldownSeconds));
    if (cooldown > TimeSpan.Zero)
    {
      var lastRequestAt = await _db.AdaptiveProgressSignals
        .AsNoTracking()
        .Where(x =>
          x.OwnerUserId == actor.UserId &&
          x.ProjectId == projectId &&
          x.Source == AdaptiveSignalSource.QuestionGeneration &&
          x.MetadataJson != null &&
          EF.Functions.ILike(x.MetadataJson, "%adaptive-question-request%"))
        .OrderByDescending(x => x.CreatedAtUtc)
        .Select(x => (DateTimeOffset?)x.CreatedAtUtc)
        .FirstOrDefaultAsync(ct);

      if (lastRequestAt.HasValue && (DateTimeOffset.UtcNow - lastRequestAt.Value) < cooldown)
      {
        return (false, "CooldownActive: Question generation cooldown active. Please wait before requesting more questions.", null);
      }
    }

    var quota = await _subscriptionService.CheckQuestionQuotaAsync(actor, request.NumberOfQuestions, ct);
    if (!quota.Allowed)
    {
      return (false, quota.Error ?? "Question quota exceeded.", null);
    }

    var sourceMode = NormalizeSourceMode(request.SourceMode);
    var sourceSelection = await SelectQuestionSourcesAsync(actor, projectId, request.LibraryItemId, sourceMode, ct);
    if (!sourceSelection.Success || sourceSelection.LibraryIds.Count == 0)
    {
      return (false, sourceSelection.Message, null);
    }

    var progress = await _progressEngine.CalculateAndSnapshotAsync(actor, projectId, ct);
    var profile = InferProfile(progress.ProgressScore, request.NumberOfQuestions);
    var sourceContext = await BuildSourceContextAsync(actor, sourceSelection.LibraryIds, request.FocusArea, profile.ComplexityLevel, ct);

    var generatedRequest = new GenerateQuestionsRequest(
      sourceSelection.PrimaryLibraryId,
      profile.QuestionType,
      profile.Difficulty,
      request.NumberOfQuestions,
      request.FocusArea,
      BuildAdaptiveInstructions(request.AdditionalInstructions, profile),
      profile.Distribution,
      sourceContext,
      sourceSelection.SourceLabel);

    var accepted = await _questionJobs.EnqueueAsync(actor, generatedRequest, ct);
    var isRandomMode = sourceMode == "random";

    await _progressEngine.LogSignalAsync(
      actor,
      projectId,
      sourceSelection.PrimaryLibraryId,
      AdaptiveSignalSource.QuestionGeneration,
      isMasterySignal: false,
      accuracy: 0.5,
      difficultyTolerance: profile.DifficultyTolerance,
      engagement: isRandomMode ? 0.9 : 0.6,
      consistency: isRandomMode ? 0.65 : 0.5,
      metadata: new
      {
        eventType = "adaptive-question-request",
        requestedQuestions = request.NumberOfQuestions,
        sourceMode = sourceMode,
        sourceCount = sourceSelection.LibraryIds.Count,
        sourceLibraryIds = sourceSelection.LibraryIds,
        modelVersion = progress.ModelVersion,
        progressScore = progress.ProgressScore,
        profile.QuestionType,
        profile.Difficulty,
        profile.Distribution,
        profile.ComplexityLevel
      },
      ct);

    await _activityLogService.LogAsync(
      actor.UserId,
      "question-requested",
      "Requested adaptive questions",
      $"{request.NumberOfQuestions} question(s), sourceMode={sourceMode}",
      projectId,
      sourceSelection.PrimaryLibraryId,
      request.NumberOfQuestions,
      isStudyActivity: true,
      ct: ct);

    return (true, "Accepted", new AdaptiveQuestionSubmissionResponse(
      projectId,
      accepted.JobId,
      accepted.Status,
      sourceMode,
      sourceSelection.LibraryIds.Count,
      sourceSelection.LibraryIds,
      profile.Difficulty,
      profile.ComplexityLevel,
      profile.Distribution,
      progress.ProgressScore,
      progress.ProgressLevel,
      progress.ModelVersion));
  }

  public async Task<(bool Success, string Message, AdaptiveChatResponse? Data)> SendAdaptiveChatAsync(
    CurrentUser actor,
    Guid projectId,
    AdaptiveChatRequest request,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);

    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var aiTier = string.IsNullOrWhiteSpace(request.AiTier) ? _aiOptions.ChatAccessTier : request.AiTier.Trim();
    var chatAccess = await _subscriptionService.CheckChatAccessAsync(actor, aiTier, ct);
    if (!chatAccess.Allowed)
    {
      return (false, chatAccess.Error ?? "Chat access not allowed for your subscription.", null);
    }

    if (!_chatProviderRouter.TryGetProvider(aiTier, out _))
    {
      return (false, $"Requested AI tier '{aiTier}' is not configured on the server.", null);
    }

    var libraryItemId = request.LibraryItemId;
    if (!libraryItemId.HasValue || libraryItemId == Guid.Empty)
    {
      libraryItemId = await _db.LibraryItems
        .AsNoTracking()
        .Where(x => x.ProjectId == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted)
        .OrderByDescending(x => x.UpdatedAtUtc)
        .Select(x => (Guid?)x.Id)
        .FirstOrDefaultAsync(ct);

      if (!libraryItemId.HasValue)
      {
        return (false, "No library item found in project for adaptive chat.", null);
      }
    }

    var chunkCount = await _db.LibraryChunks
      .AsNoTracking()
      .CountAsync(x => x.LibraryItemId == libraryItemId.Value && x.OwnerUserId == actor.UserId, ct);
    if (chunkCount == 0)
    {
      await _ingestionService.IngestAsync(libraryItemId.Value, actor.UserId, ct);
    }

    var attempt = await _chatService.TryChatAsync(
      actor,
      new ChatRequest(libraryItemId.Value, request.SessionId, request.Message, aiTier, request.IncludeWeb),
      ct);

    if (!attempt.Success || attempt.Data is null)
    {
      return (false, attempt.Message, null);
    }

    await _progressEngine.LogSignalAsync(
      actor,
      projectId,
      libraryItemId,
      AdaptiveSignalSource.ChatInteraction,
      isMasterySignal: false,
      accuracy: 0.5,
      difficultyTolerance: 0.5,
      engagement: 0.7,
      consistency: 0.5,
      metadata: new
      {
        eventType = "adaptive-chat",
        sessionId = attempt.Data.SessionId,
        aiTier,
        includeWeb = request.IncludeWeb
      },
      ct);

    await _activityLogService.LogAsync(
      actor.UserId,
      "adaptive-chat",
      "Used adaptive chat",
      $"tier={aiTier}; includeWeb={request.IncludeWeb}",
      projectId,
      libraryItemId,
      ct: ct);

    var progress = await _progressEngine.CalculateAndSnapshotAsync(actor, projectId, ct);

    return (true, "OK", new AdaptiveChatResponse(projectId, libraryItemId.Value, attempt.Data, aiTier, progress.ProgressScore, progress.ProgressLevel, progress.ModelVersion));
  }

  public async Task<(bool Success, string Message, AdaptiveChatProvidersResponse? Data)> ListAccessibleChatProvidersAsync(
    CurrentUser actor,
    Guid projectId,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var summary = await _subscriptionService.GetSummaryAsync(actor, ct);
    var configured = _chatProviderRouter.GetConfiguredProviders();

    var items = configured
      .Where(x => x.IsConfigured && summary.AllowedChatTiers.Contains(x.Tier, StringComparer.OrdinalIgnoreCase))
      .Select(x => new AdaptiveChatProviderItem(
        x.Tier,
        x.Provider,
        x.Model,
        x.Tier.Equals(_aiOptions.ChatAccessTier, StringComparison.OrdinalIgnoreCase)))
      .ToList();

    return (true, "OK", new AdaptiveChatProvidersResponse(projectId, items));
  }

  public async Task<(bool Success, string Message, AdaptiveChatSessionsResponse? Data)> ListChatSessionsAsync(
    CurrentUser actor,
    Guid projectId,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var sessions = await _db.LibraryChatSessions
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId)
      .Join(
        _db.LibraryItems.AsNoTracking().Where(x => x.OwnerUserId == actor.UserId && !x.IsDeleted && x.ProjectId == projectId),
        s => s.LibraryItemId,
        l => l.Id,
        (s, l) => new
        {
          SessionId = s.Id,
          LibraryItemId = l.Id,
          LibraryTitle = l.Title,
          SessionTitle = s.Title,
          UpdatedAtUtc = s.UpdatedAtUtc,
          CreatedAtUtc = s.CreatedAtUtc
        })
      .OrderByDescending(x => x.UpdatedAtUtc)
      .Select(x => new AdaptiveChatSessionItem(
        x.SessionId,
        x.LibraryItemId,
        x.LibraryTitle,
        x.SessionTitle,
        x.UpdatedAtUtc,
        x.CreatedAtUtc))
      .ToListAsync(ct);

    return (true, "OK", new AdaptiveChatSessionsResponse(projectId, sessions.Count, sessions));
  }

  public async Task<(bool Success, string Message, AdaptiveChatLibrariesResponse? Data)> ListChatLibrariesAsync(
    CurrentUser actor,
    Guid projectId,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var items = await _db.LibraryItems
      .AsNoTracking()
      .Where(x =>
        x.OwnerUserId == actor.UserId &&
        !x.IsDeleted &&
        x.ProjectId == projectId &&
        (x.LibraryItemType == LibraryItemType.Note || x.IngestionStatus == LibraryIngestionStatus.Ready))
      .OrderByDescending(x => x.UpdatedAtUtc)
      .Select(x => new AdaptiveChatLibraryItem(
        x.Id,
        x.Title,
        x.LibraryItemType.ToString(),
        x.IngestionStatus,
        x.UpdatedAtUtc))
      .ToListAsync(ct);

    return (true, "OK", new AdaptiveChatLibrariesResponse(projectId, items.Count, items));
  }

  public async Task<(bool Success, string Message, AdaptiveChatMessagesResponse? Data)> ListChatMessagesAsync(
    CurrentUser actor,
    Guid projectId,
    Guid sessionId,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var session = await _db.LibraryChatSessions
      .AsNoTracking()
      .Join(
        _db.LibraryItems.AsNoTracking().Where(x => x.OwnerUserId == actor.UserId && !x.IsDeleted && x.ProjectId == projectId),
        s => s.LibraryItemId,
        l => l.Id,
        (s, l) => new { Session = s, Library = l })
      .Where(x => x.Session.Id == sessionId && x.Session.OwnerUserId == actor.UserId)
      .Select(x => new { x.Session.Id })
      .FirstOrDefaultAsync(ct);

    if (session is null)
    {
      return (false, "Chat session not found for this project.", null);
    }

    var messages = await _db.LibraryChatMessages
      .AsNoTracking()
      .Where(x => x.SessionId == sessionId)
      .OrderBy(x => x.CreatedAtUtc)
      .Select(x => new AdaptiveChatMessageItem(
        x.Id,
        x.Role == ChatMessageRole.User ? "user" : "assistant",
        x.Content,
        x.CreatedAtUtc))
      .ToListAsync(ct);

    return (true, "OK", new AdaptiveChatMessagesResponse(projectId, sessionId, messages.Count, messages));
  }

  public async Task<(bool Success, string Message, AdaptiveDeleteChatSessionResponse? Data)> DeleteChatSessionAsync(
    CurrentUser actor,
    Guid projectId,
    Guid sessionId,
    CancellationToken ct = default)
  {
    var projectExists = await _db.ProjectItems
      .AsNoTracking()
      .AnyAsync(x => x.Id == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted, ct);
    if (!projectExists)
    {
      return (false, "Project not found.", null);
    }

    var session = await _db.LibraryChatSessions
      .Join(
        _db.LibraryItems.Where(x => x.OwnerUserId == actor.UserId && !x.IsDeleted && x.ProjectId == projectId),
        s => s.LibraryItemId,
        l => l.Id,
        (s, l) => s)
      .FirstOrDefaultAsync(x => x.Id == sessionId && x.OwnerUserId == actor.UserId, ct);

    if (session is null)
    {
      return (false, "Chat session not found for this project.", null);
    }

    _db.LibraryChatSessions.Remove(session);
    await _db.SaveChangesAsync(ct);

    return (true, "Chat session deleted permanently.", new AdaptiveDeleteChatSessionResponse(projectId, sessionId, true));
  }

  private static string BuildAdaptiveInstructions(string? userInstructions, AdaptiveProfile profile)
  {
    var adaptive = $"Adaptive profile => complexity-level:{profile.ComplexityLevel}/10; inferred-difficulty:{profile.Difficulty}; exact-distribution:{profile.Distribution}; cognitive-target:{profile.CognitiveTarget}.";
    return string.IsNullOrWhiteSpace(userInstructions)
      ? adaptive
      : $"{userInstructions.Trim()} {adaptive}";
  }

  private static AdaptiveProfile InferProfile(double progressScore, int numberOfQuestions)
  {
    // progressive scaling (not only fixed tier labels)
    var complexity = (int)Math.Clamp(Math.Round((progressScore / 10.0) + 1), 1, 10);

    var difficulty = progressScore switch
    {
      < 30 => "easy",
      < 65 => "medium",
      _ => "hard"
    };

    var mcqRatio = progressScore switch
    {
      < 30 => 0.70,
      < 65 => 0.50,
      < 80 => 0.40,
      _ => 0.25
    };

    var shortRatio = progressScore switch
    {
      < 30 => 0.25,
      < 65 => 0.30,
      < 80 => 0.30,
      _ => 0.25
    };

    var essayRatio = 1 - mcqRatio - shortRatio;

    var mcq = (int)Math.Floor(numberOfQuestions * mcqRatio);
    var shortAnswer = (int)Math.Floor(numberOfQuestions * shortRatio);
    var essay = Math.Max(0, numberOfQuestions - mcq - shortAnswer);

    // ensure each bucket has at least one when possible
    if (numberOfQuestions >= 3)
    {
      if (mcq == 0) mcq = 1;
      if (shortAnswer == 0) shortAnswer = 1;
      essay = Math.Max(1, numberOfQuestions - mcq - shortAnswer);
    }

    // rebalance overflow
    while ((mcq + shortAnswer + essay) > numberOfQuestions)
    {
      if (mcq > shortAnswer && mcq > 1) mcq--;
      else if (shortAnswer > 1) shortAnswer--;
      else if (essay > 1) essay--;
      else break;
    }

    var distribution = $"multiple-choice={mcq};short-answer={shortAnswer};essay={essay}";
    var questionType = "mixed";

    var cognitive = complexity switch
    {
      <= 3 => "recall-understanding",
      <= 6 => "application-analysis",
      <= 8 => "analysis-evaluation",
      _ => "evaluation-creation"
    };

    return new AdaptiveProfile(questionType, difficulty, complexity, distribution, cognitive, AdaptiveProgressEngine.DifficultyToTolerance(difficulty));
  }

  private sealed record AdaptiveProfile(
    string QuestionType,
    string Difficulty,
    int ComplexityLevel,
    string Distribution,
    string CognitiveTarget,
    double DifficultyTolerance);

  private static string NormalizeSourceMode(string? sourceMode)
    => sourceMode?.Trim().ToLowerInvariant() == "single" ? "single" : "random";

  private async Task<SourceSelectionResult> SelectQuestionSourcesAsync(
    CurrentUser actor,
    Guid projectId,
    Guid? requestedLibraryItemId,
    string sourceMode,
    CancellationToken ct)
  {
    if (sourceMode == "single")
    {
      var selectedSingle = await SelectSingleLibraryAsync(actor, projectId, requestedLibraryItemId, ct);
      return selectedSingle.Success
        ? new SourceSelectionResult(true, selectedSingle.Message, selectedSingle.LibraryId!.Value, [selectedSingle.LibraryId.Value], $"single:{selectedSingle.LibraryId.Value}")
        : new SourceSelectionResult(false, selectedSingle.Message, Guid.Empty, [], string.Empty);
    }

    var libraries = await _db.LibraryItems
      .AsNoTracking()
      .Where(x =>
        x.ProjectId == projectId &&
        x.OwnerUserId == actor.UserId &&
        !x.IsDeleted &&
        (x.LibraryItemType == LibraryItemType.Note || x.IngestionStatus == LibraryIngestionStatus.Ready))
      .OrderByDescending(x => x.UpdatedAtUtc)
      .Select(x => new LibraryPickCandidate(
        x.Id,
        x.Title,
        x.AiSummary,
        x.AiLastAnalyzedAtUtc,
        x.UpdatedAtUtc,
        x.LibraryItemType,
        x.IngestionStatus))
      .ToListAsync(ct);

    if (libraries.Count == 0)
    {
      var totals = await _db.LibraryItems
        .AsNoTracking()
        .Where(x => x.ProjectId == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted)
        .Select(x => new { x.LibraryItemType, x.IngestionStatus })
        .ToListAsync(ct);

      var totalCount = totals.Count;
      var notReadyCount = totals.Count(x => x.LibraryItemType != LibraryItemType.Note && x.IngestionStatus != LibraryIngestionStatus.Ready);

      var message = totalCount == 0
        ? "No library item found in project for adaptive generation."
        : notReadyCount > 0
          ? $"No ready library content found in this project yet. {notReadyCount} item(s) are still processing or failed ingestion. Add a note or wait for ingestion to complete."
          : "No library item found in project for adaptive generation.";

      return new SourceSelectionResult(false, message, Guid.Empty, [], string.Empty);
    }

    var ids = new List<Guid>();

    if (requestedLibraryItemId.HasValue && requestedLibraryItemId != Guid.Empty)
    {
      var existsReady = libraries.Any(x => x.Id == requestedLibraryItemId.Value);
      if (!existsReady)
      {
        var actual = await _db.LibraryItems.AsNoTracking()
          .Where(x => x.Id == requestedLibraryItemId.Value && x.ProjectId == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted)
          .Select(x => new { x.Id, x.LibraryItemType, x.IngestionStatus })
          .SingleOrDefaultAsync(ct);

        if (actual is null)
        {
          return new SourceSelectionResult(false, "Requested library item not found in project.", Guid.Empty, [], string.Empty);
        }

        if (actual.LibraryItemType != LibraryItemType.Note && actual.IngestionStatus != LibraryIngestionStatus.Ready)
        {
          return new SourceSelectionResult(false, $"Requested library content is not ready (status: {actual.IngestionStatus}).", Guid.Empty, [], string.Empty);
        }

        // If we get here, it should have been in the ready list, but keep a safe message.
        return new SourceSelectionResult(false, "Requested library item could not be selected for adaptive generation.", Guid.Empty, [], string.Empty);
      }

      ids.Add(requestedLibraryItemId.Value);
    }

    var take = Math.Min(3, libraries.Count);
    while (ids.Count < take)
    {
      var next = SelectWeightedRandomLibrary(libraries, ids);
      if (next == Guid.Empty)
      {
        break;
      }
      ids.Add(next);
    }

    if (ids.Count == 0)
    {
      ids.Add(libraries[0].Id);
    }

    return new SourceSelectionResult(true, "OK", ids[0], ids, $"random:{string.Join(",", ids)}");
  }

  private async Task<(bool Success, string Message, Guid? LibraryId)> SelectSingleLibraryAsync(
    CurrentUser actor,
    Guid projectId,
    Guid? requestedLibraryItemId,
    CancellationToken ct)
  {
    if (!requestedLibraryItemId.HasValue || requestedLibraryItemId == Guid.Empty)
    {
      return (false, "libraryItemId is required when sourceMode is 'single'.", null);
    }

    var item = await _db.LibraryItems.AsNoTracking()
      .Where(x => x.Id == requestedLibraryItemId.Value && x.ProjectId == projectId && x.OwnerUserId == actor.UserId && !x.IsDeleted)
      .Select(x => new { x.Id, x.LibraryItemType, x.IngestionStatus })
      .SingleOrDefaultAsync(ct);

    if (item is null)
    {
      return (false, "Requested library item not found in project.", null);
    }

    if (item.LibraryItemType != LibraryItemType.Note && item.IngestionStatus != LibraryIngestionStatus.Ready)
    {
      return (false, $"Library content is not ready (status: {item.IngestionStatus}).", null);
    }

    return (true, "OK", requestedLibraryItemId.Value);
  }

  private static Guid SelectWeightedRandomLibrary(
    IReadOnlyList<LibraryPickCandidate> libraries,
    IReadOnlyCollection<Guid> excluded)
  {
    var candidates = libraries
      .Where(x => !excluded.Contains(x.Id))
      .Select(x =>
      {
        var hasSummary = !string.IsNullOrWhiteSpace(x.AiSummary);
        var freshnessDays = x.AiLastAnalyzedAtUtc is DateTimeOffset analyzed
          ? Math.Max(0, (DateTimeOffset.UtcNow - analyzed).TotalDays)
          : 999;
        var freshnessBoost = freshnessDays < 3 ? 1.0 : freshnessDays < 14 ? 0.6 : 0.3;
        var baseWeight = hasSummary ? 2.0 : 0.8;
        var weight = Math.Max(0.1, baseWeight + freshnessBoost);
        return (Id: x.Id, Weight: weight);
      })
      .ToList();

    if (candidates.Count == 0)
    {
      return Guid.Empty;
    }

    var total = candidates.Sum(x => x.Weight);
    var roll = Random.Shared.NextDouble() * total;
    var acc = 0d;
    foreach (var candidate in candidates)
    {
      acc += candidate.Weight;
      if (roll <= acc)
      {
        return candidate.Id;
      }
    }

    return candidates[0].Id;
  }

  private async Task<string> BuildSourceContextAsync(
    CurrentUser actor,
    IReadOnlyList<Guid> libraryIds,
    string? focusArea,
    int complexity,
    CancellationToken ct)
  {
    var focus = focusArea?.Trim().ToLowerInvariant() ?? string.Empty;
    var segments = await _db.LibraryInsightSegments
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId && libraryIds.Contains(x.LibraryItemId))
      .OrderByDescending(x => x.QuestionabilityScore)
      .ThenByDescending(x => x.DifficultyScore)
      .Take(60)
      .Select(x => new
      {
        x.LibraryItemId,
        x.Heading,
        x.Summary,
        x.KeywordsJson,
        x.DifficultyScore,
        x.QuestionabilityScore
      })
      .ToListAsync(ct);

    var libraries = await _db.LibraryItems
      .AsNoTracking()
      .Where(x =>
        x.OwnerUserId == actor.UserId &&
        libraryIds.Contains(x.Id) &&
        !x.IsDeleted &&
        (x.LibraryItemType == LibraryItemType.Note || x.IngestionStatus == LibraryIngestionStatus.Ready))
      .Select(x => new { x.Id, x.Title, x.AiSummary, x.Content, x.LibraryItemType, x.IngestionStatus })
      .ToListAsync(ct);

    var lines = new List<string>(64)
    {
      "Adaptive source context (high relevance only).",
      $"Complexity target: {complexity}/10.",
      $"Focus area: {(string.IsNullOrWhiteSpace(focusArea) ? "general" : focusArea.Trim())}.",
      "Use this as primary source over raw content."
    };

    foreach (var library in libraries)
    {
      lines.Add($"[Library:{library.Id}] Title: {library.Title}");
      if (!string.IsNullOrWhiteSpace(library.AiSummary))
      {
        lines.Add($"Summary: {library.AiSummary}");
      }

      var relevant = segments
        .Where(s => s.LibraryItemId == library.Id)
        .OrderByDescending(s => ScoreSegment(s.Summary, s.Heading, s.KeywordsJson, s.DifficultyScore, s.QuestionabilityScore, focus))
        .Take(6)
        .ToList();

      if (relevant.Count == 0 && !string.IsNullOrWhiteSpace(library.Content))
      {
        var fallback = library.Content.Length > 700 ? library.Content[..700] : library.Content;
        lines.Add($"Fallback: {fallback}");
      }
      else
      {
        foreach (var item in relevant)
        {
          lines.Add($"- [{item.Heading}] {item.Summary}");
        }
      }
    }

    var joined = string.Join("\n", lines);
    return joined.Length <= 8000 ? joined : joined[..8000];
  }

  private static double ScoreSegment(
    string summary,
    string heading,
    string keywordsJson,
    double difficultyScore,
    double questionabilityScore,
    string normalizedFocus)
  {
    var relevance = 0d;
    if (!string.IsNullOrWhiteSpace(normalizedFocus))
    {
      if (summary.Contains(normalizedFocus, StringComparison.OrdinalIgnoreCase)) relevance += 2.5;
      if (heading.Contains(normalizedFocus, StringComparison.OrdinalIgnoreCase)) relevance += 2.5;
      if (keywordsJson.Contains(normalizedFocus, StringComparison.OrdinalIgnoreCase)) relevance += 2.0;
    }

    return relevance + (questionabilityScore * 1.8) + (difficultyScore * 1.2);
  }

  private sealed record SourceSelectionResult(
    bool Success,
    string Message,
    Guid PrimaryLibraryId,
    IReadOnlyList<Guid> LibraryIds,
    string SourceLabel);

  private sealed record LibraryPickCandidate(
    Guid Id,
    string Title,
    string AiSummary,
    DateTimeOffset? AiLastAnalyzedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    LibraryItemType LibraryItemType,
    string IngestionStatus);
}
