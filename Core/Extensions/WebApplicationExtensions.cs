using System.Text;
using System.Security.Claims;
using Core.Infrastructure;
using Core.Infrastructure.Analytics;
using Core.Infrastructure.Caching;
using Core.Infrastructure.Logging;
using Core.Infrastructure.Adaptive;
using Core.Infrastructure.Ai;
using Core.Infrastructure.Security;
using Core.Infrastructure.Admin;
using Core.Infrastructure.Persistence.Ai;
using Core.Infrastructure.Persistence.Adaptive;
using Core.Infrastructure.Persistence.ExploreCatalog;
using Core.Infrastructure.Persistence.Feedback;
using Core.Infrastructure.Persistence.Features;
using Core.Infrastructure.Identity;
using Core.Infrastructure.Persistence;
using Core.Infrastructure.Persistence.Projects;
using Core.Infrastructure.Persistence.Support;
using Core.Infrastructure.Persistence.UsersLibrary;
using Core.Infrastructure.Storage.UsersLibrary;
using Core.Infrastructure.Storage;
using Core.Infrastructure.Subscriptions;
using Core.Infrastructure.Reports;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using FastEndpoints.Swagger;
using StackExchange.Redis;
using System.Threading.RateLimiting;

namespace Core.Extensions;

public static class WebApplicationExtensions
{
  private const string CorsPolicyName = "FrontendCors";

  public static WebApplicationBuilder AddCoreServices(this WebApplicationBuilder builder)
  {
    builder.Logging.ClearProviders();
    builder.Logging.AddSimpleConsole(options =>
    {
      options.SingleLine = true;
      options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
      options.IncludeScopes = false;
    });

    builder.Services.AddEndpointsApiExplorer();

    builder.Services.AddPostgresDb(builder.Configuration);

    var jwtOptions = BuildJwtOptions(builder.Configuration);
    builder.Services.AddSingleton(jwtOptions);

    builder.Services
      .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
      .AddJwtBearer(options =>
      {
        options.TokenValidationParameters = new TokenValidationParameters
        {
          ValidateIssuer = true,
          ValidateAudience = true,
          ValidateIssuerSigningKey = true,
          ValidateLifetime = true,
          ValidIssuer = jwtOptions.Issuer,
          ValidAudience = jwtOptions.Audience,
          IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
          ClockSkew = TimeSpan.FromSeconds(30)
        };
      });

    builder.Services.AddAuthorization();
    var corsOrigins = BuildCorsOrigins(builder.Configuration);
    builder.Services.AddCors(options =>
    {
      options.AddPolicy(CorsPolicyName, policy =>
      {
        policy
          .WithOrigins(corsOrigins)
          .AllowAnyHeader()
          .AllowAnyMethod()
          .AllowCredentials();
      });
    });
    builder.Services.AddHttpClient();
    var appMode = new AppModeOptions
    {
      Mode = builder.Configuration["APP_MODE"]
        ?? (builder.Environment.IsDevelopment() ? "dev" : "prod")
    };
    builder.Services.AddSingleton(appMode);
    var securityHeadersOptions = new SecurityHeadersOptions
    {
      Enabled = bool.TryParse(builder.Configuration["SECURITY_HEADERS_ENABLED"], out var she) ? she : true,
      ForceHttpsRedirect = bool.TryParse(builder.Configuration["FORCE_HTTPS_REDIRECT"], out var fhr) ? fhr : false
    };
    builder.Services.AddSingleton(securityHeadersOptions);

    var outboundOptions = new OutboundRequestOptions
    {
      BlockPrivateNetwork = bool.TryParse(builder.Configuration["OUTBOUND_BLOCK_PRIVATE_NETWORK"], out var bpn) ? bpn : true,
      MaxRedirects = int.TryParse(builder.Configuration["OUTBOUND_MAX_REDIRECTS"], out var mr) ? mr : 3
    };
    builder.Services.AddSingleton(outboundOptions);
    builder.Services.AddSingleton<OutboundRequestPolicy>();

    // Named outbound client: disable auto redirects so we can validate redirect targets (SSRF guard).
    builder.Services.AddHttpClient("outbound")
      .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
      {
        AllowAutoRedirect = false,
        AutomaticDecompression = System.Net.DecompressionMethods.GZip
          | System.Net.DecompressionMethods.Deflate
          | System.Net.DecompressionMethods.Brotli
      });

    builder.Services.AddRateLimiter(options =>
    {
      options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
      options.OnRejected = async (context, token) =>
      {
        if (context.HttpContext.Response.HasStarted)
        {
          return;
        }

        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
          ApiErrorResponseFactory.FromStatus(StatusCodes.Status429TooManyRequests, "Too many requests"),
          token);
      };

      var windowSeconds = ParseInt(builder.Configuration["RATE_LIMIT_AI_WINDOW_SECONDS"], 60);
      var freeLimit = ParseInt(builder.Configuration["RATE_LIMIT_AI_FREE_PER_MINUTE"], 20);
      var basicLimit = ParseInt(builder.Configuration["RATE_LIMIT_AI_BASIC_PER_MINUTE"], 60);
      var proLimit = ParseInt(builder.Configuration["RATE_LIMIT_AI_PRO_PER_MINUTE"], 120);

      var authEnabled = bool.TryParse(builder.Configuration["RATE_LIMIT_AUTH_ENABLED"], out var ae) && ae;
      var authWindowSeconds = ParseInt(builder.Configuration["RATE_LIMIT_AUTH_WINDOW_SECONDS"], 60);
      var authPermitLimit = ParseInt(builder.Configuration["RATE_LIMIT_AUTH_PER_MINUTE"], 30);

      options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
      {
        var path = httpContext.Request.Path.Value ?? string.Empty;
        if (authEnabled && IsAuthRateLimitedPath(path))
        {
          var ip = httpContext.Connection.RemoteIpAddress?.ToString();
          var authKey = "auth-ip:" + (string.IsNullOrWhiteSpace(ip) ? "unknown" : ip);
          return RateLimitPartition.GetFixedWindowLimiter(authKey, _ => new FixedWindowRateLimiterOptions
          {
            PermitLimit = authPermitLimit,
            Window = TimeSpan.FromSeconds(authWindowSeconds),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
          });
        }

        if (!IsAiRateLimitedPath(path))
        {
          return RateLimitPartition.GetNoLimiter("nolimit");
        }

        var aiKey = GetRateLimitKey(httpContext, out var planCode);
        var permitLimit = ResolveRateLimit(planCode, freeLimit, basicLimit, proLimit);
        return RateLimitPartition.GetFixedWindowLimiter(aiKey, _ => new FixedWindowRateLimiterOptions
        {
          PermitLimit = permitLimit,
          Window = TimeSpan.FromSeconds(windowSeconds),
          QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
          QueueLimit = 0
        });
      });
    });

    // Configure AI options
    var aiOptions = BuildAiOptions(builder.Configuration);
    builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
    builder.Services.AddSingleton(aiOptions);
    builder.Services.AddSingleton<ChatProviderRouter>();
    var adaptiveOptions = BuildAdaptiveOptions(builder.Configuration);
    builder.Services.Configure<AdaptiveLearningOptions>(builder.Configuration.GetSection(AdaptiveLearningOptions.SectionName));
    builder.Services.AddSingleton(adaptiveOptions);
    var subscriptionOptions = BuildSubscriptionOptions(builder.Configuration);
    builder.Services.Configure<SubscriptionOptions>(builder.Configuration.GetSection(SubscriptionOptions.SectionName));
    builder.Services.AddSingleton(subscriptionOptions);
    var passwordResetOptions = BuildPasswordResetOptions(builder.Configuration);
    builder.Services.Configure<PasswordResetOptions>(builder.Configuration.GetSection(PasswordResetOptions.SectionName));
    builder.Services.AddSingleton(passwordResetOptions);
    var stripeOptions = BuildStripeOptions(builder.Configuration);
    builder.Services.Configure<StripeOptions>(builder.Configuration.GetSection(StripeOptions.SectionName));
    builder.Services.AddSingleton(stripeOptions);
    var redisOptions = BuildRedisOptions(builder.Configuration);
    builder.Services.Configure<RedisCacheOptions>(builder.Configuration.GetSection(RedisCacheOptions.SectionName));
    builder.Services.AddSingleton(redisOptions);

    var reportOptions = BuildReportOptions(builder.Configuration);
    builder.Services.Configure<ReportOptions>(builder.Configuration.GetSection(ReportOptions.SectionName));
    builder.Services.AddSingleton(reportOptions);
    var analyticsOptions = BuildAnalyticsOptions(builder.Configuration);
    builder.Services.Configure<AnalyticsOptions>(builder.Configuration.GetSection(AnalyticsOptions.SectionName));
    builder.Services.AddSingleton(analyticsOptions);
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    {
      var configurationOptions = ConfigurationOptions.Parse(redisOptions.ConnectionString);
      configurationOptions.AbortOnConnectFail = false;
      configurationOptions.ConnectRetry = 3;
      return ConnectionMultiplexer.Connect(configurationOptions);
    });
    builder.Services.AddSingleton<RedisCatalogCache>();

    // Register IAiClient based on provider (used for JSON generation + embeddings/RAG).
    if (aiOptions.Provider.Equals("openai", StringComparison.OrdinalIgnoreCase))
    {
      builder.Services.AddHttpClient<IAiClient, OpenAiAiClient>();
    }
    else if (aiOptions.Provider.Equals("gemini", StringComparison.OrdinalIgnoreCase))
    {
      builder.Services.AddHttpClient<IAiClient, GeminiAiClient>();
    }
    else
    {
      builder.Services.AddHttpClient<IAiClient, OllamaAiClient>();
    }

    // Register AI services
    builder.Services.AddScoped<ContentChunkingService>();
    builder.Services.AddScoped<PdfTextExtractionService>();
    builder.Services.AddScoped<UrlTextExtractionService>();
    builder.Services.AddScoped<LibraryContentIngestionService>();
    builder.Services.AddScoped<WebSearchService>();
    builder.Services.AddScoped<ChatToolsService>();
    builder.Services.AddScoped<QuestionGenerationService>();
    builder.Services.AddScoped<AnswerVerificationService>();
    builder.Services.AddScoped<AdaptiveProgressEngine>();
    builder.Services.AddScoped<AdaptiveAssessmentService>();
    builder.Services.AddScoped<AdaptiveProjectOrchestrationService>();
    builder.Services.AddSingleton<LibraryInsightService>();
    builder.Services.AddHttpClient<LibraryInsightAiClient>();
    builder.Services.AddSingleton<Core.Infrastructure.Persistence.Ai.Scheduling.ConstraintTimetableScheduler>();
    builder.Services.AddSingleton<QuestionGenerationJobService>();
    builder.Services.AddHostedService<QuestionGenerationJobWorker>();
    builder.Services.AddSingleton<Core.Infrastructure.Persistence.Reports.ReportGenerationJobService>();
    builder.Services.AddHostedService<Core.Infrastructure.Persistence.Reports.ReportGenerationJobWorker>();
    builder.Services.AddHostedService<LibraryInsightWorker>();
    builder.Services.AddScoped<AiChatService>();
    builder.Services.AddScoped<TimetableGenerationService>();

    builder.Services.ConfigureHttpJsonOptions(options =>
    {
      options.SerializerOptions.Converters.Add(new LibraryItemTypeJsonConverter());
    });
    builder.Services.AddFastEndpoints();
    builder.Services.SwaggerDocument();
    builder.Services.AddHttpContextAccessor();
    builder.Services.Configure<LoggingOptions>(builder.Configuration.GetSection("Logging"));
    builder.Services.AddSingleton<SystemAlertHub>();
    builder.Services.AddSingleton<AdminSystemAlertSink>();
    builder.Services.AddSingleton<ISystemAlertSink, MultiSystemAlertSink>();
    builder.Services.AddScoped<JwtTokenService>();
    builder.Services.AddScoped<AuthService>();
    builder.Services.AddScoped<ExploreCatalogService>();
    builder.Services.AddScoped<FeedbackService>();
    builder.Services.AddScoped<FeatureRoadmapService>();
    builder.Services.AddScoped<FeatureRoadmapSeedService>();
    builder.Services.AddScoped<ProjectService>();
    builder.Services.AddScoped<SupportService>();
    builder.Services.AddScoped<LibraryService>();
    builder.Services.AddScoped<ActivityLogService>();
    builder.Services.AddScoped<AnalyticsService>();
    builder.Services.AddScoped<Core.Infrastructure.Persistence.Reports.ReportService>();
    builder.Services.AddScoped<AdminService>();
    builder.Services.AddScoped<AdminPermissionService>();
    builder.Services.Configure<AdminRetentionOptions>(builder.Configuration.GetSection("AdminRetention"));
    builder.Services.AddHostedService<AdminRetentionWorker>();
    builder.Services.AddHostedService<ActivityLogRetentionWorker>();

    var storageOptions = new ObjectStorageOptions
    {
      Provider = builder.Configuration["STORAGE_PROVIDER"] ?? "local",
      S3Endpoint = builder.Configuration["STORAGE_S3_ENDPOINT"] ?? string.Empty,
      S3AccessKeyId = builder.Configuration["STORAGE_S3_ACCESS_KEY_ID"] ?? string.Empty,
      S3SecretAccessKey = builder.Configuration["STORAGE_S3_SECRET_ACCESS_KEY"] ?? string.Empty,
      S3Bucket = builder.Configuration["STORAGE_S3_BUCKET"] ?? string.Empty,
      PublicBaseUrl = builder.Configuration["STORAGE_PUBLIC_BASE_URL"] ?? string.Empty
    };
    builder.Services.AddSingleton(storageOptions);

    if (storageOptions.Provider.Equals("s3", StringComparison.OrdinalIgnoreCase) ||
        storageOptions.Provider.Equals("r2", StringComparison.OrdinalIgnoreCase))
    {
      builder.Services.AddSingleton<Amazon.S3.IAmazonS3>(_ =>
      {
        var cfg = new Amazon.S3.AmazonS3Config
        {
          ServiceURL = storageOptions.S3Endpoint,
          ForcePathStyle = true,
          AuthenticationRegion = "auto"
        };

        var creds = new Amazon.Runtime.BasicAWSCredentials(storageOptions.S3AccessKeyId, storageOptions.S3SecretAccessKey);
        return new Amazon.S3.AmazonS3Client(creds, cfg);
      });
      builder.Services.AddScoped<IUsersLibraryFileStorage, S3UsersLibraryFileStorage>();
    }
    else
    {
      builder.Services.AddScoped<IUsersLibraryFileStorage, LocalUsersLibraryFileStorage>();
    }

    builder.Services.AddScoped<SubscriptionService>();
    builder.Services.AddHttpClient<StripeApiClient>();
    builder.Services.AddScoped<StripeBillingService>();

    return builder;
  }

  public static WebApplication UseCoreApp(this WebApplication app)
  {
    using (var scope = app.Services.CreateScope())
    {
      var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
      db.Database.Migrate();

      var authService = scope.ServiceProvider.GetRequiredService<AuthService>();
      var seedAdminEnabled = string.Equals(app.Configuration["SEED_ADMIN_ENABLED"], "true", StringComparison.OrdinalIgnoreCase);

      if (seedAdminEnabled)
      {
        var email = app.Configuration["SEED_ADMIN_EMAIL"] ?? "admin@gapai.local";
        var displayName = app.Configuration["SEED_ADMIN_DISPLAYNAME"] ?? "demo_admin";
        var name = app.Configuration["SEED_ADMIN_NAME"] ?? "Demo Admin";
        var password = app.Configuration["SEED_ADMIN_PASSWORD"];

        if (string.IsNullOrWhiteSpace(password))
        {
          app.Logger.LogWarning("SEED_ADMIN_ENABLED=true but SEED_ADMIN_PASSWORD is not set; admin seeding skipped.");
          password = null;
        }

        if (!string.IsNullOrWhiteSpace(password))
        {
          authService.SeedAdminIfMissing(email, displayName, name, password, role: "admin");
        }
      }

      var subscriptionService = scope.ServiceProvider.GetRequiredService<SubscriptionService>();
      subscriptionService.SeedPlansIfMissingAsync().GetAwaiter().GetResult();
      var exploreCatalogService = scope.ServiceProvider.GetRequiredService<ExploreCatalogService>();
      exploreCatalogService.SeedDefaultCatalogIfMissingAsync().GetAwaiter().GetResult();
      var supportService = scope.ServiceProvider.GetRequiredService<SupportService>();
      supportService.SeedDefaultsIfMissingAsync().GetAwaiter().GetResult();

      // Seed Coming Soon roadmap cards only when explicitly enabled.
      var seedComingSoonEnabled = string.Equals(app.Configuration["SEED_COMING_SOON_ENABLED"], "true", StringComparison.OrdinalIgnoreCase);

      if (seedComingSoonEnabled)
      {
        var ownerAdminId = db.Users
          .AsNoTracking()
          .Where(x => !x.IsDeleted && (x.Role == "admin" || x.Role == "superadmin"))
          .OrderBy(x => x.CreatedAtUtc)
          .Select(x => (Guid?)x.Id)
          .FirstOrDefault();

        if (ownerAdminId.HasValue)
        {
          var roadmapSeed = scope.ServiceProvider.GetRequiredService<FeatureRoadmapSeedService>();
          roadmapSeed.SeedDefaultsIfMissingAsync(ownerAdminId.Value).GetAwaiter().GetResult();
        }
      }
    }

    StartupConfigurationValidator.LogWarnings(app);

    if (app.Environment.IsDevelopment())
    {
      app.UseSwaggerGen(o =>
      {
        o.Path = "/openapi/{documentName}.json";
      });
      app.MapScalarApiReference("/docs", o =>
      {
        o.Title = "Core API";
        o.AddPreferredSecuritySchemes(JwtBearerDefaults.AuthenticationScheme);
      });
    }

    var securityHeadersOptions = app.Services.GetRequiredService<SecurityHeadersOptions>();
    if (securityHeadersOptions.ForceHttpsRedirect && !app.Environment.IsDevelopment())
    {
      app.UseHttpsRedirection();
    }

    app.UseExceptionHandler(handler =>
    {
      handler.Run(async context =>
      {
        var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("UnhandledException");
        if (feature?.Error is not null)
        {
          logger.LogError(feature.Error, "Unhandled exception for {method} {path}", context.Request.Method, context.Request.Path);
        }

        if (context.Response.HasStarted)
        {
          return;
        }

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(
          ApiErrorResponseFactory.FromStatus(StatusCodes.Status500InternalServerError, "An unexpected server error occurred."),
          context.RequestAborted);
      });
    });

    app.UseMiddleware<SecurityHeadersMiddleware>();
    app.UseStaticFiles();
    app.UseCors(CorsPolicyName);
    app.UseRateLimiter();
    app.UseStatusCodePages(async statusContext =>
    {
      var response = statusContext.HttpContext.Response;
      if (response.HasStarted)
      {
        return;
      }

      if (response.ContentLength is > 0)
      {
        return;
      }

      response.ContentType = "application/json";
      await response.WriteAsJsonAsync(ApiErrorResponseFactory.FromStatus(
        response.StatusCode,
        response.StatusCode switch
        {
          StatusCodes.Status401Unauthorized => "Unauthorized",
          StatusCodes.Status403Forbidden => "Forbidden",
          StatusCodes.Status404NotFound => "Resource not found",
          StatusCodes.Status405MethodNotAllowed => "Method not allowed",
          StatusCodes.Status415UnsupportedMediaType => "Unsupported media type",
          StatusCodes.Status429TooManyRequests => "Too many requests",
          _ => "Request failed"
        }), statusContext.HttpContext.RequestAborted);
    });
    app.UseAuthentication();
    app.UseMiddleware<RequestLoggingMiddleware>();
    app.UseAuthorization();
    app.UseFastEndpoints(options =>
    {
      options.Errors.ResponseBuilder = (failures, context, statusCode) =>
        ApiErrorResponseFactory.FromFailures(failures, statusCode);
      options.Errors.ProducesMetadataType = typeof(ApiErrorResponse);
    }).UseSwaggerGen();

    return app;
  }

  private static JwtOptions BuildJwtOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

    var issuer = configuration["JWT_ISSUER"] ?? fromSection.Issuer;
    var audience = configuration["JWT_AUDIENCE"] ?? fromSection.Audience;
    var signingKey = configuration["JWT_SIGNING_KEY"] ?? fromSection.SigningKey;

    var accessTokenMinutes = ParseInt(configuration["JWT_ACCESS_TOKEN_MINUTES"], fromSection.AccessTokenMinutes);
    var refreshTokenDays = ParseInt(configuration["JWT_REFRESH_TOKEN_DAYS"], fromSection.RefreshTokenDays);

    return new JwtOptions
    {
      Issuer = issuer,
      Audience = audience,
      SigningKey = signingKey,
      AccessTokenMinutes = accessTokenMinutes,
      RefreshTokenDays = refreshTokenDays
    };
  }

  private static int ParseInt(string? value, int fallback)
    => int.TryParse(value, out var parsed) ? parsed : fallback;

  private static string[] BuildCorsOrigins(IConfiguration configuration)
  {
    var raw = configuration["CORS_ORIGINS"];
    if (string.IsNullOrWhiteSpace(raw))
    {
      return ["http://localhost:3000", "http://127.0.0.1:3000", "http://localhost:3001", "http://127.0.0.1:3001"];
    }

    var origins = raw
      .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Where(x => Uri.TryCreate(x, UriKind.Absolute, out _))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToArray();

    return origins.Length == 0
      ? ["http://localhost:3000", "http://127.0.0.1:3000", "http://localhost:3001", "http://127.0.0.1:3001"]
      : origins;
  }

  private static bool IsAiRateLimitedPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
    {
      return false;
    }

    return path.StartsWith("/api/ai/", StringComparison.OrdinalIgnoreCase)
      || path.Contains("/adaptive/", StringComparison.OrdinalIgnoreCase);
  }

  private static bool IsAuthRateLimitedPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
    {
      return false;
    }

    return path.StartsWith("/auth/login", StringComparison.OrdinalIgnoreCase)
      || path.StartsWith("/auth/register", StringComparison.OrdinalIgnoreCase)
      || path.StartsWith("/auth/refresh", StringComparison.OrdinalIgnoreCase)
      || path.StartsWith("/auth/password/forgot", StringComparison.OrdinalIgnoreCase)
      || path.StartsWith("/auth/password/reset", StringComparison.OrdinalIgnoreCase);
  }

  private static string GetRateLimitKey(HttpContext context, out string? planCode)
  {
    var userId = context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
    planCode = context.User?.FindFirstValue("plan");
    if (!string.IsNullOrWhiteSpace(userId))
    {
      return "user:" + userId;
    }

    var ip = context.Connection.RemoteIpAddress?.ToString();
    return "ip:" + (string.IsNullOrWhiteSpace(ip) ? "unknown" : ip);
  }

  private static int ResolveRateLimit(string? planCode, int freeLimit, int basicLimit, int proLimit)
  {
    if (string.IsNullOrWhiteSpace(planCode))
    {
      return freeLimit;
    }

    return planCode.Trim().ToLowerInvariant() switch
    {
      "pro" => proLimit,
      "basic" => basicLimit,
      _ => freeLimit
    };
  }

  private static long ParseLong(string? value, long fallback)
    => long.TryParse(value, out var parsed) ? parsed : fallback;

  private static double ParseDouble(string? value, double fallback)
    => double.TryParse(value, out var parsed) ? parsed : fallback;

  private static float ParseFloat(string? value, float fallback)
    => float.TryParse(value, out var parsed) ? parsed : fallback;

  private static AiOptions BuildAiOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();

    return new AiOptions
    {
      Provider = configuration["AI_PROVIDER"] ?? fromSection.Provider,
      OllamaBaseUrl = configuration["AI_OLLAMA_BASE_URL"] ?? fromSection.OllamaBaseUrl,
      OllamaChatModel = configuration["AI_OLLAMA_CHAT_MODEL"] ?? fromSection.OllamaChatModel,
      OllamaLightModel = configuration["AI_OLLAMA_LIGHT_MODEL"] ?? fromSection.OllamaLightModel,
      OllamaEmbeddingModel = configuration["AI_OLLAMA_EMBEDDING_MODEL"] ?? fromSection.OllamaEmbeddingModel,
      OllamaMaxConcurrentChat = ParseInt(configuration["AI_OLLAMA_MAX_CONCURRENT_CHAT"], fromSection.OllamaMaxConcurrentChat),
      OpenAiApiKey = configuration["AI_OPENAI_API_KEY"] ?? fromSection.OpenAiApiKey,
      OpenAiModel = configuration["AI_OPENAI_MODEL"] ?? fromSection.OpenAiModel,
      OpenAiStandardModel = configuration["AI_OPENAI_STANDARD_MODEL"] ?? fromSection.OpenAiStandardModel,
      OpenAiPremiumModel = configuration["AI_OPENAI_PREMIUM_MODEL"] ?? fromSection.OpenAiPremiumModel,
      OpenAiEmbeddingModel = configuration["AI_OPENAI_EMBEDDING_MODEL"] ?? fromSection.OpenAiEmbeddingModel,
      GeminiApiKey = configuration["AI_GEMINI_API_KEY"] ?? fromSection.GeminiApiKey,
      GeminiStandardModel = configuration["AI_GEMINI_STANDARD_MODEL"] ?? fromSection.GeminiStandardModel,
      GeminiPremiumModel = configuration["AI_GEMINI_PREMIUM_MODEL"] ?? fromSection.GeminiPremiumModel,
      GeminiEmbeddingModel = configuration["AI_GEMINI_EMBEDDING_MODEL"] ?? fromSection.GeminiEmbeddingModel,
      LocalBasicModel = configuration["AI_LOCAL_BASIC_MODEL"] ?? fromSection.LocalBasicModel,
      ChatAccessTier = configuration["AI_CHAT_ACCESS_TIER"] ?? fromSection.ChatAccessTier,
      RequestTimeoutSeconds = ParseInt(configuration["AI_REQUEST_TIMEOUT_SECONDS"], fromSection.RequestTimeoutSeconds),
      ChatTemperature = ParseDouble(configuration["AI_CHAT_TEMPERATURE"], fromSection.ChatTemperature),
      ChatMaxTokens = ParseInt(configuration["AI_CHAT_MAX_TOKENS"], fromSection.ChatMaxTokens),
      WebSearchMaxResults = ParseInt(configuration["AI_WEB_SEARCH_MAX_RESULTS"], fromSection.WebSearchMaxResults),
      ChatQualityMinScore = ParseInt(configuration["AI_CHAT_QUALITY_MIN_SCORE"], fromSection.ChatQualityMinScore),
      ChatQualityRetries = ParseInt(configuration["AI_CHAT_QUALITY_RETRIES"], fromSection.ChatQualityRetries),
      ChunkSize = ParseInt(configuration["AI_CHUNK_SIZE"], fromSection.ChunkSize),
      ChunkOverlap = ParseInt(configuration["AI_CHUNK_OVERLAP"], fromSection.ChunkOverlap),
      TopK = ParseInt(configuration["AI_TOP_K"], fromSection.TopK),
      SimilarityThreshold = ParseFloat(configuration["AI_SIMILARITY_THRESHOLD"], fromSection.SimilarityThreshold),
      MaxFileSizeBytes = ParseLong(configuration["AI_MAX_FILE_SIZE_BYTES"], fromSection.MaxFileSizeBytes),
      MaxUrlBytes = ParseInt(configuration["AI_MAX_URL_BYTES"], fromSection.MaxUrlBytes),
      MaxUrlContentChars = ParseInt(configuration["AI_MAX_URL_CONTENT_CHARS"], fromSection.MaxUrlContentChars),
      MinUrlContentChars = ParseInt(configuration["AI_MIN_URL_CONTENT_CHARS"], fromSection.MinUrlContentChars)
    };
  }

  private static AdaptiveLearningOptions BuildAdaptiveOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(AdaptiveLearningOptions.SectionName).Get<AdaptiveLearningOptions>() ?? new AdaptiveLearningOptions();

    return new AdaptiveLearningOptions
    {
      SuspendDirectAiRoutes = bool.TryParse(configuration["ADAPTIVE_SUSPEND_DIRECT_AI_ROUTES"], out var suspend)
        ? suspend
        : fromSection.SuspendDirectAiRoutes,
      ProgressModelVersion = configuration["ADAPTIVE_PROGRESS_MODEL_VERSION"] ?? fromSection.ProgressModelVersion,
      SignalWindowDays = ParseInt(configuration["ADAPTIVE_SIGNAL_WINDOW_DAYS"], fromSection.SignalWindowDays),
      DecayLambdaPerDay = ParseDouble(configuration["ADAPTIVE_DECAY_LAMBDA_PER_DAY"], fromSection.DecayLambdaPerDay),
      ActivityWeight = ParseDouble(configuration["ADAPTIVE_ACTIVITY_WEIGHT"], fromSection.ActivityWeight),
      MasteryWeight = ParseDouble(configuration["ADAPTIVE_MASTERY_WEIGHT"], fromSection.MasteryWeight),
      AccuracyWeight = ParseDouble(configuration["ADAPTIVE_ACCURACY_WEIGHT"], fromSection.AccuracyWeight),
      DifficultyToleranceWeight = ParseDouble(configuration["ADAPTIVE_DIFFICULTY_WEIGHT"], fromSection.DifficultyToleranceWeight),
      ConsistencyWeight = ParseDouble(configuration["ADAPTIVE_CONSISTENCY_WEIGHT"], fromSection.ConsistencyWeight)
      ,
      EvaluationCooldownSeconds = ParseInt(configuration["ADAPTIVE_EVALUATION_COOLDOWN_SECONDS"], fromSection.EvaluationCooldownSeconds),
      QuestionGenerationCooldownSeconds = ParseInt(configuration["ADAPTIVE_QUESTION_COOLDOWN_SECONDS"], fromSection.QuestionGenerationCooldownSeconds)
    };
  }

  private static SubscriptionOptions BuildSubscriptionOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(SubscriptionOptions.SectionName).Get<SubscriptionOptions>() ?? new SubscriptionOptions();

    return new SubscriptionOptions
    {
      EnableDevelopmentUnlimitedAccess = bool.TryParse(configuration["SUBSCRIPTION_ENABLE_DEVELOPMENT_UNLIMITED_ACCESS"], out var enabled)
        ? enabled
        : fromSection.EnableDevelopmentUnlimitedAccess,
      UnlimitedAccessEmails = (configuration["SUBSCRIPTION_UNLIMITED_ACCESS_EMAILS"]?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        ?? fromSection.UnlimitedAccessEmails)
    };
  }

  private static PasswordResetOptions BuildPasswordResetOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(PasswordResetOptions.SectionName).Get<PasswordResetOptions>() ?? new PasswordResetOptions();

    return new PasswordResetOptions
    {
      TokenMinutes = ParseInt(configuration["PASSWORD_RESET_TOKEN_MINUTES"], fromSection.TokenMinutes),
      DebugReturnToken = bool.TryParse(configuration["PASSWORD_RESET_DEBUG_RETURN_TOKEN"], out var debug)
        ? debug
        : fromSection.DebugReturnToken,
      DebugLogToken = bool.TryParse(configuration["PASSWORD_RESET_DEBUG_LOG_TOKEN"], out var debugLog)
        ? debugLog
        : fromSection.DebugLogToken,
      ResetDashboardUrl = configuration["PASSWORD_RESET_DASHBOARD_URL"] ?? fromSection.ResetDashboardUrl,
      ForgotPerEmailWindowMinutes = ParseInt(configuration["PASSWORD_RESET_FORGOT_WINDOW_MINUTES"], fromSection.ForgotPerEmailWindowMinutes),
      ForgotPerEmailMax = ParseInt(configuration["PASSWORD_RESET_FORGOT_MAX_PER_WINDOW"], fromSection.ForgotPerEmailMax)
    };
  }

  private static StripeOptions BuildStripeOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(StripeOptions.SectionName).Get<StripeOptions>() ?? new StripeOptions();

    return new StripeOptions
    {
      Enabled = bool.TryParse(configuration["STRIPE_ENABLED"], out var enabled)
        ? enabled
        : fromSection.Enabled,
      SecretKey = configuration["STRIPE_SECRET_KEY"] ?? fromSection.SecretKey,
      WebhookSecret = configuration["STRIPE_WEBHOOK_SECRET"] ?? fromSection.WebhookSecret,
      SuccessUrl = configuration["STRIPE_SUCCESS_URL"] ?? fromSection.SuccessUrl,
      CancelUrl = configuration["STRIPE_CANCEL_URL"] ?? fromSection.CancelUrl,
      PortalReturnUrl = configuration["STRIPE_PORTAL_RETURN_URL"] ?? fromSection.PortalReturnUrl,
      BasicPriceId = configuration["STRIPE_PRICE_ID_BASIC"] ?? fromSection.BasicPriceId,
      ProPriceId = configuration["STRIPE_PRICE_ID_PRO"] ?? fromSection.ProPriceId,
      WebhookToleranceSeconds = ParseInt(configuration["STRIPE_WEBHOOK_TOLERANCE_SECONDS"], fromSection.WebhookToleranceSeconds)
    };
  }

  private static AnalyticsOptions BuildAnalyticsOptions(IConfiguration configuration)
  {
    return new AnalyticsOptions
    {
      ActivityRetentionDays = ParseInt(
        configuration["ANALYTICS_ACTIVITY_RETENTION_DAYS"] ??
        configuration[$"{AnalyticsOptions.SectionName}:ActivityRetentionDays"],
        180)
    };
  }

  private static RedisCacheOptions BuildRedisOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(RedisCacheOptions.SectionName).Get<RedisCacheOptions>() ?? new RedisCacheOptions();

    return new RedisCacheOptions
    {
      ConnectionString = configuration["REDIS_CONNECTION_STRING"] ?? fromSection.ConnectionString,
      InstanceName = configuration["REDIS_INSTANCE_NAME"] ?? fromSection.InstanceName,
      ExploreCacheMinutes = ParseInt(configuration["REDIS_EXPLORE_CACHE_MINUTES"], fromSection.ExploreCacheMinutes)
    };
  }

  private static ReportOptions BuildReportOptions(IConfiguration configuration)
  {
    var fromSection = configuration.GetSection(ReportOptions.SectionName).Get<ReportOptions>() ?? new ReportOptions();

    return new ReportOptions
    {
      DefaultTier = configuration["REPORT_DEFAULT_TIER"] ?? fromSection.DefaultTier,
      MaxWebSources = ParseInt(configuration["REPORT_MAX_WEB_SOURCES"], fromSection.MaxWebSources),
      MaxUserUrls = ParseInt(configuration["REPORT_MAX_USER_URLS"], fromSection.MaxUserUrls),
      MaxExtractCharsPerSource = ParseInt(configuration["REPORT_MAX_EXTRACT_CHARS_PER_SOURCE"], fromSection.MaxExtractCharsPerSource),
      MaxCombinedSourceChars = ParseInt(configuration["REPORT_MAX_COMBINED_SOURCE_CHARS"], fromSection.MaxCombinedSourceChars),
      MaxReportMarkdownChars = ParseInt(configuration["REPORT_MAX_REPORT_MARKDOWN_CHARS"], fromSection.MaxReportMarkdownChars),
      MinSourcesRequired = ParseInt(configuration["REPORT_MIN_SOURCES_REQUIRED"], fromSection.MinSourcesRequired),
      MinDistinctCitationsRequired = ParseInt(configuration["REPORT_MIN_DISTINCT_CITATIONS_REQUIRED"], fromSection.MinDistinctCitationsRequired),
      MinReportMarkdownChars = ParseInt(configuration["REPORT_MIN_MARKDOWN_CHARS"], fromSection.MinReportMarkdownChars),
      GenerationMaxAttempts = ParseInt(configuration["REPORT_GENERATION_MAX_ATTEMPTS"], fromSection.GenerationMaxAttempts),
      PreferredDomainsCsv = configuration["REPORT_PREFERRED_DOMAINS"] ?? fromSection.PreferredDomainsCsv,
      ValidationEnabled = bool.TryParse(configuration["REPORT_VALIDATION_ENABLED"], out var ve) ? ve : fromSection.ValidationEnabled,
      ValidationTier = configuration["REPORT_VALIDATION_TIER"] ?? fromSection.ValidationTier
    };
  }
}
