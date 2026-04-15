# Core Backend Map

## Overview
This project is a .NET 9 backend using FastEndpoints with a practical vertical-slice structure.

## Environment
This project is configured primarily via environment variables (local dev uses `Core/.env`).

Baseline:
- `APP_MODE=dev|prod` (separate from `ASPNETCORE_ENVIRONMENT`)
- Postgres: `CONNECTION_STRING` (or `POSTGRES_*`)
- Redis: `REDIS_CONNECTION_STRING`
- JWT: `JWT_SIGNING_KEY` (use a long random secret for prod)

Uploads storage:
- Default is `STORAGE_PROVIDER=local` (stores files under `Core/wwwroot/uploads`)
- For production use object storage (Cloudflare R2 / S3-compatible):
  - `STORAGE_PROVIDER=s3` (or `r2`)
  - `STORAGE_S3_ENDPOINT` (R2 endpoint URL)
  - `STORAGE_S3_ACCESS_KEY_ID`
  - `STORAGE_S3_SECRET_ACCESS_KEY`
  - `STORAGE_S3_BUCKET`
  - `STORAGE_PUBLIC_BASE_URL` (public base URL that serves `${key}`)

Security toggles (recommended on in prod):
- `SECURITY_HEADERS_ENABLED=true`
- `FORCE_HTTPS_REDIRECT=true`
- `OUTBOUND_BLOCK_PRIVATE_NETWORK=true`
- `RATE_LIMIT_AUTH_ENABLED=true` (brute-force protection for auth endpoints)

Stripe (optional):
- `STRIPE_ENABLED=true`
- `STRIPE_SECRET_KEY`
- `STRIPE_WEBHOOK_SECRET`
- `STRIPE_PRICE_ID_BASIC`, `STRIPE_PRICE_ID_PRO`

Notes:
- When `APP_MODE=prod`, the app logs warnings for unsafe prod configs (it does not block startup).
- Demo/admin seeding is explicit opt-in only; development mode no longer auto-seeds.
- `SEED_ADMIN_ENABLED=true` requires `SEED_ADMIN_PASSWORD` to be set or seeding is skipped.

Code is mainly organized by:
- `Features/`: HTTP endpoints grouped by use case
- `Infrastructure/`: services, persistence, auth, AI, storage, config
- `Domain/`: entities and domain enums/models
- `Shared/`: cross-cutting helpers/contracts
- `Extensions/`: app/service registration and framework extensions

If you want to change a feature, start in `Features/` and then follow the service used in `Infrastructure/`.

---

## High-Level Structure

```txt
Core/
  Program.cs
  README.md
  Docs/
  Features/
  Domain/
  Infrastructure/
  Extensions/
  Shared/
  Migrations/
  wwwroot/
```

---

## System Endpoints
- `GET /health` returns `200` when DB + Redis are reachable, else `503`.
- `GET /admin/billing/stripe/webhooks` (admin-only) lists recently received Stripe webhook receipts for debugging.

## Reports
- `POST /projects/{projectId}/reports` creates an academic report from project library context + optional web sources.
- `GET /projects/{projectId}/reports/{reportId}` returns the latest report version + sources.
- `POST /projects/{projectId}/reports/{reportId}/edit` applies an edit instruction and creates a new version.

---

## Entry Files

### `Core/Program.cs`
Application startup entry point.

Uses:
- `Core/Extensions/WebApplicationExtensions.cs`

What it does:
- builds the app
- registers services
- configures middleware/endpoints
- starts the server

### `Core/Extensions/WebApplicationExtensions.cs`
Main composition root.

This is where to look when you want to know:
- what services are registered in DI
- how JWT is configured
- how AI options are loaded
- how adaptive learning is enabled
- how FastEndpoints/OpenAPI are wired

### `Core/Infrastructure/PostgresSetup.cs`
Database connection setup.

This is where PostgreSQL is configured and where connection string handling starts.

---

## Features Folder

`Core/Features/` contains endpoint slices.  
If you want to find the route for something, start here.

### `Core/Features/Authentication/`
Everything related to login/session/auth user endpoints.

Important files:
- `Register/RegisterEndpoint.cs`
- `Login/LoginEndpoint.cs`
- `RefreshToken/RefreshTokenEndpoint.cs`
- `Logout/LogoutEndpoint.cs`
- `Me/MeEndpoint.cs`
- `Promote/PromoteEndpoint.cs`
- `AuthHttpExtensions.cs`
- `AuthResponse.cs`

Uses:
- `Core/Infrastructure/Identity/AuthService.cs`
- `Core/Infrastructure/Identity/JwtTokenService.cs`
- `Core/Infrastructure/Identity/AuthContracts.cs`
- `Core/Extensions/PasswordExtensions.cs` if password hashing helpers are involved

If you want to change:
- login/register logic -> check `Infrastructure/Identity/`
- auth response shape -> check `Features/Authentication/AuthResponse.cs`

### `Core/Features/LibraryItems/`
All user library item endpoints.

Important files:
- `Create/CreateLibraryItemEndpoint.cs`
- `List/ListLibraryItemsEndpoint.cs`
- `GetById/GetLibraryItemByIdEndpoint.cs`
- `Update/UpdateLibraryItemEndpoint.cs`
- `Delete/DeleteLibraryItemEndpoint.cs`
- `LibraryItemsDtos.cs`
- `LibraryItemsHttpExtensions.cs`
- `LibraryItemTypeParser.cs`

Uses:
- `Core/Infrastructure/Persistence/UsersLibrary/LibraryService.cs`
- `Core/Infrastructure/Persistence/UsersLibrary/LibraryContracts.cs`
- `Core/Infrastructure/Storage/UsersLibrary/`
- `Core/Infrastructure/Persistence/Ai/LibraryContentIngestionService.cs`
- `Core/Infrastructure/Persistence/Adaptive/LibraryInsightService.cs`

If you want to change:
- upload/save file behavior -> `Infrastructure/Storage/UsersLibrary/`
- library business rules -> `LibraryService.cs`
- request/response HTTP shape -> files in this feature folder

### `Core/Features/Projects/`
Project CRUD, project library listing, available libraries, and adaptive AI under a project.

Important files:
- `Create/CreateProjectEndpoint.cs`
- `List/ListProjectsEndpoint.cs`
- `GetById/GetProjectByIdEndpoint.cs`
- `Update/UpdateProjectEndpoint.cs`
- `Delete/DeleteProjectEndpoint.cs`
- `Libraries/ListProjectLibrariesEndpoint.cs`
- `AvailableLibraries/ListAvailableProjectLibrariesEndpoint.cs`
- `ProjectDtos.cs`

Uses:
- `Core/Infrastructure/Persistence/Projects/ProjectService.cs`
- `Core/Infrastructure/Persistence/Projects/ProjectContracts.cs`

Important note:
- project list/get now include progress summary fields from adaptive snapshots

### `Core/Features/Projects/Adaptive/`
Controlled public AI entrypoints used by the frontend.

Important files:
- `AdaptiveAiEndpoints.cs`

This file contains routes for:
- adaptive question generation
- job status/result polling
- adaptive chat
- progress read
- batch answer evaluation
- progress report

Uses:
- `Core/Infrastructure/Persistence/Adaptive/AdaptiveProjectOrchestrationService.cs`
- `Core/Infrastructure/Persistence/Adaptive/AdaptiveAssessmentService.cs`
- `Core/Infrastructure/Persistence/Adaptive/AdaptiveProgressEngine.cs`
- `Core/Infrastructure/Subscriptions/SubscriptionService.cs`

If you want to understand the full adaptive flow, this is the first feature file to open.

### `Core/Features/Subscriptions/`
Subscription/plan endpoints.

Important files:
- `SubscriptionEndpoints.cs`

Contains:
- public plan listing
- current user subscription summary
- admin manual plan assignment for testing/internal operations

### `Core/Features/Ai/`
Underlying direct AI routes.

Important files:
- `Chat/ChatEndpoint.cs`
- `GenerateQuestions/GenerateQuestionsEndpoint.cs`
- `GenerateQuestions/QuestionGenerationJobEndpoints.cs`
- `Timetable/GenerateTimetableEndpoint.cs`
- `Verify/VerifyAnswerEndpoint.cs`
- `DirectAiRouteGuard.cs`

Important note:
- these direct routes are suspended when adaptive route suspension is enabled
- they still exist for internal reuse

Uses:
- `Core/Infrastructure/Persistence/Ai/`

### `Core/Features/ExploreCatalog/`
Public/admin explore/category feature area.

Important files:
- `CatalogDtos.cs`
- category/explore read/admin endpoint folders if present

Uses:
- `Core/Infrastructure/Persistence/ExploreCatalog/ExploreCatalogService.cs`
- `Core/Infrastructure/Persistence/ExploreCatalog/ExploreCatalogContracts.cs`

Purpose:
- lets students discover external study resources by category/search
- seeded with a large built-in catalog on startup
- supports admin mutation and public read access

### `Core/Features/Weather/`
Simple sample/weather endpoint.

Important file:
- `WeatherForecastEndpoint.cs`

### `Core/Features/Users/` and `Core/Features/Orders/`
Reserved or partial feature areas. Check here if new slices are added later.

---

## Infrastructure Folder

This is where actual behavior lives after the endpoint receives a request.

### `Core/Infrastructure/AppDbContext.cs`
Main EF Core DbContext.

Contains:
- `DbSet<>` declarations
- table mapping
- indexes
- relationships

If you want to know what tables exist or how entities are stored, open this file first.

### `Core/Infrastructure/AppDbContextFactory.cs`
Design-time DbContext factory for EF migrations.

Used by:
- `dotnet ef migrations add ...`
- `dotnet ef database update`

### `Core/Infrastructure/Identity/`
Authentication and token logic.

Important files:
- `AuthService.cs`: register/login/refresh/logout business logic
- `JwtTokenService.cs`: creates JWTs and refresh tokens
- `JwtOptions.cs`: auth config model
- `AuthContracts.cs`: auth service request/result contracts

Used by:
- `Features/Authentication/`

### `Core/Infrastructure/Persistence/UsersLibrary/`
Library item business logic.

Important files:
- `LibraryService.cs`
- `LibraryContracts.cs`

This is where to change:
- create/update/delete behavior
- list filtering/pagination
- validation/business rules

Uses:
- `AppDbContext`
- `Storage/UsersLibrary`
- AI ingestion and insight services

### `Core/Infrastructure/Storage/UsersLibrary/`
Actual file storage abstraction and implementation for docs uploads.

Important files:
- `IUsersLibraryFileStorage.cs`
- `LocalUsersLibraryFileStorage.cs`

If you later move from local disk to S3, this is the folder you will replace/extend.

### `Core/Infrastructure/Persistence/Projects/`
Project business logic.

Important files:
- `ProjectService.cs`
- `ProjectContracts.cs`

Handles:
- project CRUD
- attaching libraries
- project list counts
- progress summary loading for project cards

### `Core/Infrastructure/Persistence/ExploreCatalog/`
Explore/category service layer.

Important files:
- `ExploreCatalogService.cs`
- `ExploreCatalogContracts.cs`

What it handles:
- category CRUD for admins
- explore CRUD for admins
- anonymous/public listing and filtering
- automatic default explore data seeding

### `Core/Infrastructure/Ai/`
AI provider abstraction and configuration.

Important files:
- `AiOptions.cs`
- `IAiClient.cs`
- `OllamaAiClient.cs`
- `OpenAiAiClient.cs`

This is where to look when you want to know:
- which model/provider is used
- how Ollama vs OpenAI is selected
- what AI config is available

### `Core/Infrastructure/Persistence/Ai/`
Core AI workflow services.

Important files:
- `QuestionGenerationService.cs`
- `QuestionGenerationJobs.cs`
- `AnswerVerificationService.cs`
- `AiChatService.cs`
- `TimetableGenerationService.cs`
- `LibraryContentIngestionService.cs`
- `PdfTextExtractionService.cs`
- `ContentChunkingService.cs`
- `AiContracts.cs`
- `AiChatContracts.cs`

What each does:
- `QuestionGenerationService.cs`: generate and validate questions
- `QuestionGenerationJobs.cs`: in-memory background job queue/status/result
- `AnswerVerificationService.cs`: grade MCQ, short-answer, essay
- `AiChatService.cs`: RAG-style chat over library content
- `TimetableGenerationService.cs`: timetable generation
- `LibraryContentIngestionService.cs`: ingest docs/url/note content into AI pipeline
- `PdfTextExtractionService.cs`: extract text from uploaded PDFs
- `ContentChunkingService.cs`: split text for retrieval

Used by:
- `Features/Ai/`
- `Features/Projects/Adaptive/`
- `Persistence/UsersLibrary/LibraryService.cs`

### `Core/Infrastructure/Adaptive/`
Adaptive learning config.

Important files:
- `AdaptiveLearningOptions.cs`

### `Core/Infrastructure/Subscriptions/`
Subscription plans, entitlements, quota checks, and development testing bypass.

Important files:
- `SubscriptionOptions.cs`
- `SubscriptionContracts.cs`
- `SubscriptionService.cs`

What it handles:
- seeded plans (`free`, `basic`, `pro`)
- current user subscription summary
- question quota enforcement
- essay grading quota enforcement
- docs/page quota enforcement
- chat tier access checks
- unlimited local testing bypass

### `Core/Infrastructure/Persistence/Adaptive/`
Adaptive learning engine and orchestration.

Important files:
- `AdaptiveProgressEngine.cs`
- `AdaptiveProjectOrchestrationService.cs`
- `AdaptiveAssessmentService.cs`
- `AdaptiveContracts.cs`
- `LibraryInsightService.cs`
- `LibraryInsightAiClient.cs`

What each does:
- `AdaptiveProgressEngine.cs`: computes progress score from signals
- `AdaptiveProjectOrchestrationService.cs`: chooses sources, infers difficulty, queues question jobs
- `AdaptiveAssessmentService.cs`: batch-evaluates answers and returns updated progress
- `AdaptiveContracts.cs`: DTO/contracts used by adaptive services
- `LibraryInsightService.cs`: background analysis of library content for better targeting
- `LibraryInsightAiClient.cs`: lightweight model client for insight summarization/classification

Used by:
- `Features/Projects/Adaptive/`

### `Core/Infrastructure/Clock/` and `Core/Infrastructure/Observability/`
Reserved support areas for time abstraction and logging/monitoring patterns.

---

## Domain Folder

### `Core/Domain/Entities/`
Main persisted entities and enums.

This is where to look for:
- `AppUser`
- `ProjectItem`
- `LibraryItem`
- `Category`
- `Explore`
- AI/adaptive entities such as chunks, sessions, messages, signals, snapshots

If you want to know what data a feature owns, open the entity here first.

Subscription-related entities now also live under:
- `Core/Domain/Entities/Subscriptions/`

### `Core/Domain/Common/`
Shared domain-level primitives or supporting models.

---

## Shared Folder

### `Core/Shared/Contracts/`
Cross-feature helper contracts and current-user utilities.

Important example:
- claims/current user mapping helpers

### `Core/Shared/Behaviors/`
Cross-cutting pipeline or reusable behavior helpers.

### `Core/Shared/Exceptions/`
Shared exception types or API error mapping support.

### `Core/Shared/Pagination/`
Pagination helpers/models if shared across features.

---

## Extensions Folder

Framework/helper extensions live here.

Important things found here include:
- app startup registration
- JSON enum conversion helpers
- password helpers
- endpoint/web app helper extensions

Examples:
- `WebApplicationExtensions.cs`
- `LibraryItemTypeJsonConverter.cs`
- `PasswordExtensions.cs`

If JSON input/output for enums is behaving strangely, check this folder.

---

## Docs Folder

### `Core/Docs/ProjectSummary.md`
Short summary of what the backend does.

### `Core/Docs/FrontendIntegration.md`
Frontend-focused API reference:
- URLs
- request/response shapes
- polling flow
- auth refresh pattern
- error shapes

If frontend needs implementation details, this is the file to open.

---

## Migrations Folder

### `Core/Migrations/`
EF Core migrations history.

Use this folder when:
- schema changed
- you need to inspect what table/column was added
- you need to understand DB evolution

---

## Static Files

### `Core/wwwroot/uploads/`
Local uploaded docs storage.

Used by:
- `LocalUsersLibraryFileStorage.cs`

---

## How To Find Things Quickly

### I want auth
Open:
- `Core/Features/Authentication/`
- `Core/Infrastructure/Identity/`

### I want project CRUD
Open:
- `Core/Features/Projects/`
- `Core/Infrastructure/Persistence/Projects/ProjectService.cs`

### I want library CRUD/uploads
Open:
- `Core/Features/LibraryItems/`
- `Core/Infrastructure/Persistence/UsersLibrary/LibraryService.cs`
- `Core/Infrastructure/Storage/UsersLibrary/`

### I want AI question generation
Open:
- `Core/Features/Projects/Adaptive/AdaptiveAiEndpoints.cs`
- `Core/Infrastructure/Persistence/Ai/QuestionGenerationService.cs`
- `Core/Infrastructure/Persistence/Ai/QuestionGenerationJobs.cs`

### I want answer grading
Open:
- `Core/Infrastructure/Persistence/Ai/AnswerVerificationService.cs`
- `Core/Infrastructure/Persistence/Adaptive/AdaptiveAssessmentService.cs`

### I want adaptive progress
Open:
- `Core/Infrastructure/Persistence/Adaptive/AdaptiveProgressEngine.cs`
- `Core/Features/Projects/Adaptive/AdaptiveAiEndpoints.cs`

### I want subscriptions / plans / limits
Open:
- `Core/Features/Subscriptions/SubscriptionEndpoints.cs`
- `Core/Infrastructure/Subscriptions/SubscriptionService.cs`
- `Core/Domain/Entities/Subscriptions/`
- `Core/Features/Authentication/Me/MeEndpoint.cs`

### I want AI provider/model config
Open:
- `Core/Infrastructure/Ai/AiOptions.cs`
- `Core/Infrastructure/Ai/OllamaAiClient.cs`
- `Core/Infrastructure/Ai/OpenAiAiClient.cs`
- `Core/.env`
- `Core/appsettings.json`

### I want DB schema
Open:
- `Core/Infrastructure/AppDbContext.cs`
- `Core/Domain/Entities/`
- `Core/Migrations/`

### I want frontend contract details
Open:
- `Core/Docs/FrontendIntegration.md`

### I want explore/search resources
Open:
- `Core/Features/ExploreCatalog/`
- `Core/Infrastructure/Persistence/ExploreCatalog/ExploreCatalogService.cs`
- `Core/Docs/FrontendIntegration.md`
