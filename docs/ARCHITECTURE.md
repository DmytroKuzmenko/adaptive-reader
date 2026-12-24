# Adaptive Reader: Architecture (v1)

This document describes the architecture for the MVP defined in [MVP_SPEC.md](MVP_SPEC.md).
It is intentionally small. Every element here is justified by an MVP requirement; later roadmap phases are only mentioned where a cheap choice today prevents an expensive rewrite tomorrow.

Decisions with their alternatives are recorded in [DECISIONS.md](DECISIONS.md). The build order is in [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md).

---

## 1. Shape

A **modular monolith**: one ASP.NET Core process, one PostgreSQL database, one Angular single-page application. In production the API serves the built Angular files, so there is exactly one application container plus the database.

```mermaid
flowchart LR
    subgraph Browser
        SPA[Angular SPA<br/>library · reader · vocabulary]
    end

    subgraph "AdaptiveReader.Api (ASP.NET Core)"
        EP[Minimal API endpoints<br/>auth · documents · progress · vocabulary · explanations · speech]
        subgraph "AdaptiveReader.Core"
            LIB[Library<br/>import & segmentation]
            RD[Reading<br/>progress]
            VOC[Vocabulary<br/>items & encounters]
            EXP[Explanations<br/>request → stored result]
            SP[Speech<br/>clip cache]
            USR[Users<br/>current user]
            DB[(AppDbContext<br/>EF Core)]
        end
        subgraph "AdaptiveReader.Providers"
            LLM[LLM adapter]
            TTS[TTS adapter]
        end
    end

    PG[(PostgreSQL)]
    LLMAPI[LLM API]
    TTSAPI[TTS API]

    SPA -- JSON over HTTPS, cookie auth --> EP
    EP --> LIB & RD & VOC & EXP & SP & USR
    LIB & RD & VOC & EXP & SP & USR --> DB
    DB --> PG
    EXP -. IExplanationProvider .-> LLM
    SP -. ITextToSpeechProvider .-> TTS
    LLM --> LLMAPI
    TTS --> TTSAPI
```

Dependency direction: `Api → Providers → Core`, and `Api → Core`. `Core` references EF Core and Npgsql but no vendor AI or speech SDK. `Providers` references `Core` to implement its interfaces. Nothing references `Api`.

All work is **synchronous per HTTP request** in the MVP: import, segmentation, explanation, and TTS complete within the request. There is no background worker, queue, or job table. The trigger for revisiting this is documented in [DECISIONS.md](DECISIONS.md#d9-synchronous-processing-no-background-workers).

## 2. Repository layout

```text
adaptive-reader/
  AdaptiveReader.sln
  src/
    AdaptiveReader.Api/            host: Program.cs, endpoint groups, auth, DI composition, SPA hosting
    AdaptiveReader.Core/           modules, entities, EF Core DbContext + migrations, provider interfaces, fakes
    AdaptiveReader.Providers/      real adapters for the LLM and TTS services (vendor SDK / HttpClient lives here only)
  tests/
    AdaptiveReader.Core.Tests/     unit tests (xUnit): segmentation, normalisation, cache keys, progress maths
    AdaptiveReader.Api.Tests/      integration tests: WebApplicationFactory + Testcontainers PostgreSQL, fake providers
  evals/
    AdaptiveReader.Evals/          offline evaluation harness (console), datasets/, reports/ (D17)
  web/                             Angular workspace (single app)
  samples/                         public-domain sample texts used by the development seed
  compose.yaml                     PostgreSQL for local development; app service added in the packaging slice
  .github/workflows/ci.yml         build + test for backend and frontend
  docs/
  CLAUDE.md
```

### Backend structure inside `Core`

Modules are folders and namespaces, not projects. A module owns its entities, its EF configuration, and the classes that hold behaviour. There is **no service class per entity**; a class exists only when there is logic beyond a query.

```text
AdaptiveReader.Core/
  Users/          User, ICurrentUser
  Library/        Document, Section, Sentence, DocumentLanguage, TextNormalizer, SectionSplitter, SentenceSplitter, DocumentImporter
  Reading/        ReadingProgress, ProgressCalculator
  Vocabulary/     VocabularyItem, WordEncounter, VocabularyStatus, HeadwordNormalizer, VocabularyService
  Explanations/   IExplanationProvider, ExplanationRequest, ExplanationResult, GeneratedExplanation, ExplanationService,
                  ExplanationCacheKey, ExplanationPrompts (versioned), FakeExplanationProvider
  Speech/         ITextToSpeechProvider, SpeechRequest, SpeechResult, AudioClip, SpeechService, FakeTextToSpeechProvider
  Persistence/    AppDbContext, entity configurations, Migrations/
```

Allowed references between modules (no cycles):

| Module | May use |
|---|---|
| Users | – |
| Library | Users |
| Reading | Users, Library |
| Vocabulary | Users, Library (reads `Sentence` to validate and snapshot) |
| Explanations | Users, Library (reads sentence context) |
| Speech | – (text in, audio out; knows nothing about documents) |
| Persistence | all entity types (it is the composition point for the schema) |

Composition across modules happens in `Api` endpoints (for example, the section endpoint returns sentences from Library plus encounters from Vocabulary).

### Endpoints in `Api`

Minimal APIs, one `Map<Module>Endpoints()` extension per module, all under `/api`. Request and response DTOs are records defined next to the endpoints. Endpoints call module classes or `AppDbContext` directly; they do not contain business rules.

Conventions:

- Errors are RFC 9457 `ProblemDetails` with an extra `code` property (`duplicate_document`, `explanation_unavailable`, `speech_unavailable`, `validation_failed`, …). Codes are listed in one static class. The class is `ErrorCodes` in `AdaptiveReader.Api/Endpoints`; ProblemDetails produced by the framework (unknown route, unhandled exception) get a generic code (`not_found`, `internal_error`, …) so that every error response carries one.
- Resources of another user are `404`.
- `GET /api/health` is anonymous and checks the database connection.
- OpenAPI document generated in development; the frontend derives TypeScript types from it (see §7).

## 3. Frontend structure

Angular standalone components with signals for state; no NgRx or other state library. Routing per feature. Angular Material for the components that are hard to get right on mobile (bottom sheet, dialogs, list, form fields); custom CSS for the reading surface itself.

```text
web/src/app/
  core/
    api/           generated types + thin HTTP services per backend module
    auth/          login state, guard, 401 interceptor
    errors/        ProblemDetails mapping, snackbar
  features/
    auth/          login page
    library/       document list, import form
    reader/        section page, paragraph/sentence rendering, tokenisation, selection, action sheet,
                   explanation panel, listen button, progress tracker
    vocabulary/    list, item detail
    settings/      explanation language
  shared/          small presentational pieces
```

Reader rendering rules (deterministic, client-side):

- The section payload is rendered as paragraphs → sentences → tokens. Tokens come from a Unicode-aware tokeniser (see MVP_SPEC S9). Rendering never changes the text; token spans are only for hit-testing.
- Selection state is a signal `{ sentenceId, kind, text }`. The action sheet reads it; the explanation and speech services receive it. The API validates it again.
- Progress tracking uses an `IntersectionObserver` on sentence elements and a throttled `PUT`.
- Reader settings (font size) are local-storage only.

## 4. Database

PostgreSQL is the only store. It holds deterministic state, the stored AI outputs with their metadata, and the TTS clip cache.

- Schema is owned by EF Core migrations in `Core/Persistence/Migrations`. Migrations are applied at startup in development and test; in production they are applied by the same binary with a `--migrate` switch before the app starts (a documented manual step in the compose deployment).
- No stored procedures, triggers, or database-side logic.
- JSON columns (`jsonb`) only for `GeneratedExplanation.Result`, which is opaque AI output.
- Audio bytes are stored in `bytea`. Clip sizes are tens of kilobytes; a single user produces a few hundred per month. Object storage is not justified.
- IDs are `uuid` generated as version 7 by the application.

### Domain model

```mermaid
erDiagram
    User ||--o{ Document : owns
    User ||--o{ VocabularyItem : owns
    User ||--o{ ReadingProgress : has
    User ||--o{ GeneratedExplanation : owns
    Document ||--|{ Section : contains
    Section ||--|{ Sentence : contains
    Document ||--o| ReadingProgress : "position in"
    VocabularyItem ||--o{ WordEncounter : "met as"
    Sentence o|--o{ WordEncounter : "source (nullable)"
    Sentence ||--o{ GeneratedExplanation : context
    AudioClip {
        string CacheKey
        bytes Data
    }
```

| Entity | Key fields | Notes |
|---|---|---|
| `User` | `Id`, `ExplanationLanguage`, `CreatedAt` | One row seeded. No credentials stored. |
| `Document` | `Id`, `UserId`, `Title`, `Language` (`de`/`en`), `NormalizedText`, `ContentHash` (SHA-256 of language + text), `WordCount`, `CreatedAt` | Unique `(UserId, ContentHash)`. Immutable except `Title`. Library ordering uses `ReadingProgress.UpdatedAt`, falling back to `CreatedAt`. |
| `Section` | `Id`, `DocumentId`, `Order`, `Title` | Unique `(DocumentId, Order)`. Cascade delete. |
| `Sentence` | `Id`, `SectionId`, `Order`, `ParagraphIndex`, `Text` | Unique `(SectionId, Order)`, which also serves lookups by `SectionId`, so there is no separate index. Cascade delete. |
| `ReadingProgress` | PK `(UserId, DocumentId)`, `SectionId`, `SentenceId`, `UpdatedAt` | Cascade delete with the document. |
| `VocabularyItem` | `Id`, `UserId`, `Language`, `Headword`, `NormalizedHeadword`, `Status`, `CreatedAt`, `UpdatedAt` | Unique `(UserId, Language, NormalizedHeadword)`. |
| `WordEncounter` | `Id`, `VocabularyItemId`, `SentenceId?`, `SurfaceForm`, `SentenceText`, `DocumentTitle`, `DocumentId?`, `SectionId?`, `Note?`, `CreatedAt` | Cascade delete with the item; `SentenceId`, `DocumentId`, `SectionId` set null when the document is deleted. Unique `(VocabularyItemId, SentenceId)` where `SentenceId` is not null. |
| `GeneratedExplanation` | `Id`, `UserId`, `CacheKey`, `SentenceId`, `Kind`, `TargetLanguage`, `ExplanationLanguage`, `SelectedText`, `ContextText`, `Result` (jsonb), `Provider`, `Model`, `PromptVersion`, `InputTokens?`, `OutputTokens?`, `LatencyMs`, `EstimatedCostUsd?` (Slice 9), `CreatedAt` | Index `(UserId, CacheKey, CreatedAt desc)`. Sentence-local: `SentenceId` is required and part of `CacheKey`; cascade delete with the sentence. An identical sentence in another document is a different sentence with its own explanations. |
| `AiCacheHit` | `Id`, `UserId`, `Feature`, `Model`, `OccurredAt` | One request answered from stored AI output (MVP_SPEC S16); generations are counted from their own rows. Index `(UserId, OccurredAt)`. Slice 9. |
| `AudioClip` | `Id`, `CacheKey`, `Language`, `Text`, `Provider`, `Model`, `Voice`, `ContentType`, `Data` (bytea), `CreatedByUserId?`, `LatencyMs`, `CreatedAt` | Unique `CacheKey`. Not user-owned: it is a cache of provider output for identical input. |

Why these units and not others:

- **Sentence is the addressable unit.** Reading position, encounters, explanation context, and TTS all need something smaller than a section and larger than a token. Storing sentences (instead of offsets into section text) gives stable ids that survive future improvements to the splitter, at the cost of one table with roughly ten thousand rows per novel. That is not a problem for PostgreSQL.
- **Paragraph is an index, not a table.** Nothing references a paragraph; it only affects rendering.
- **Section exists from day one** because a public-domain novel without chapters is unusable on a phone, and retrofitting it would move the progress anchor. An importer that creates one section per document costs nothing extra.
- **Word vs lemma vs surface form.** The MVP has no lemmatiser and must not become a linguistics project. Identity is the user-confirmed headword string, normalised for comparison. The surface form is kept on the encounter. The AI may *suggest* a headword; the user confirms it. When Phase 2 or 3 needs `Lexeme` with part of speech, the headword column becomes the lemma and a nullable `LexemeId` can be added without touching encounters.
- **Phrase = item with spaces.** Same table, same rules, capped at 100 characters. Separate phrase handling can be added by a flag later.
- **Vocabulary is per language** through the `Language` column and the unique key; there is no `LanguageProfile` because the MVP has no per-language setting. `User.ExplanationLanguage` is the only preference.
- **Repeated encounters** of the same headword produce one item and many encounters. An encounter is created only by an explicit user save in the MVP; automatic detection is Phase 2 and would add a `Source` column, not a new table.
- **Encounters snapshot their context** (sentence text and document title) so that deleting a document does not delete learning history.
- **Ownership** is a `UserId` on every aggregate root (`Document`, `ReadingProgress`, `VocabularyItem`, `GeneratedExplanation`). Child rows inherit ownership through their parent. Every query starts from `ICurrentUser.Id`. Nothing in the schema assumes a single user.

## 5. Deterministic state versus AI output

| | Deterministic state | AI output |
|---|---|---|
| Examples | documents, sentences, progress, vocabulary items, encounters, notes | explanations, TTS audio |
| Source of truth | user actions and deterministic code | an external probabilistic model |
| Stored as | normal relational columns | `GeneratedExplanation.Result` (jsonb) and `AudioClip.Data`, always with `Provider`, `Model`/`Voice`, `PromptVersion` |
| May be regenerated | never (only edited by the user) | yes, any time; a new row supersedes the old |
| May be deleted without loss | no | yes (it is a cache with metadata) |
| Flows into the other side | – | only through an explicit user action that copies values (save headword, save note) |

Rules enforced in code review: no module writes deterministic tables based on provider output; no provider type leaks out of `Providers`; every stored AI result records who produced it and with which prompt version.

## 6. External provider boundaries

Both integrations follow the same pattern: a small interface in `Core` expressed in domain terms, exactly one real implementation in `Providers`, one fake in `Core`, and a service in `Core` that owns validation, storage, and cache lookup so the provider only translates a request into an API call.

### 6.1 Explanations

```csharp
// Core/Explanations (contract sketch, not implementation)
public sealed record ExplanationRequest(
    DocumentLanguage TargetLanguage,
    string ExplanationLanguage,
    ExplanationKind Kind,          // Word | Phrase | Sentence
    string SelectedText,
    string ContextText,            // sentence ± neighbours, already capped
    string PromptVersion);

public sealed record ExplanationResult(
    ExplanationContent Content,    // the structured fields from MVP_SPEC S12
    string Provider, string Model,
    int? InputTokens, int? OutputTokens);

// The provider streams: raw output chunks, a Reset marker before a second attempt, and one Completed(result).
public interface IExplanationProvider
{
    IAsyncEnumerable<ExplanationStreamItem> StreamAsync(ExplanationRequest request, CancellationToken ct);
}
```

As built in Slice 8: `ContextText` is an `ExplanationContext(Previous, Sentence, Next)` record, and there is a single streaming method; the non-streaming endpoint reads the same stream to its end, so caching, validation, and storage exist once.

- `ExplanationService` builds the context, computes the cache key (`SHA-256(sentenceId | kind | explanationLanguage | promptVersion | normalisedSelectedText)`), looks up storage, calls the provider once on a miss, stores the validated result, and returns it with `cached` metadata. It never retries; that is the adapter's job (below).
- **Prompt version** is a constant in `ExplanationPrompts` (`"v1"`). It changes whenever the prompt text or the expected output schema changes. It is part of the cache key, so old rows are never served for a new prompt, and stays stored on every row for debugging.
- **Model identification** is returned by the provider from the API response, not from configuration, so the stored value reflects what actually ran.
- **Structured output**: the provider asks the model for JSON matching the content schema and deserialises it inside the adapter; unknown fields are ignored, missing required fields make the attempt invalid.
- **Resilience is owned by the adapter** and wraps the *complete* operation: HTTP request → response parsing → structured-output validation. Maximum two attempts in total, 30-second timeout per attempt. A second attempt happens only for transient HTTP/network failures (timeouts, 408, 429, 5xx) or invalid/unparsable structured output. The `HttpClient` used by the adapter has **no** retry handler of its own, so independent retry loops cannot multiply provider calls; `ExplanationService` and the endpoint do not retry either. After the second failure the adapter throws `ExplanationProviderException`.
- **Failure** surfaces as `503 explanation_unavailable`; nothing is stored, the client can retry.
- **Cost control**: caching by key, input capped at 2,000 characters of context, output capped at ~400 tokens, one small model. Token usage is stored per row and logged, so monthly cost is answerable from the database.
- **OpenRouter (D19)**: the same adapter with `Type = OpenRouter`; a request policy in the OpenAI SDK pipeline adds `provider: { require_parameters: true, data_collection: "deny" }` (and `zdr` when configured) to every request, and the per-call `usage.cost` is read from the SDK's raw usage object and stored as the call's cost.
- **Adapter implementation (D15)**: the real adapter is `ChatClientExplanationProvider` over `Microsoft.Extensions.AI` `IChatClient`, created by `OpenAIChatClientFactory` for a paid OpenAI model (D18); an optional `BaseUrl` points it at another OpenAI-compatible endpoint. The OpenAI SDK's own retry policy is switched off (`ClientRetryPolicy(0)`); a test proves that a 429 costs exactly two HTTP requests.
- **Streaming**: `IExplanationProvider.StreamAsync` yielding raw output chunks plus a final `ExplanationResult`. `ExplanationService` extracts fields that are complete in the partial JSON and forwards them as `field` events, validates and stores the final result, then emits `done` (event contract in MVP_SPEC S12). On a second attempt the adapter yields a reset marker first. A cache hit never calls the provider.
- **Development without a key**: `Providers:Explanation:Type = Fake` returns a deterministic canned result that echoes the input (`meaningInContext = "[fake] …"`). Integration tests always use the fake. The real adapter has a narrow unit test on request building and response parsing with recorded JSON fixtures; no test calls the network.
- Configuration (`ExplanationOptions`, section `Providers:Explanation`): `Type` (`Fake` | `OpenRouter` | `OpenAI`), `ApiKey` (secret), `Model` (`vendor/model` on OpenRouter), `BaseUrl?`, `ZeroDataRetention` (OpenRouter only), `TimeoutSeconds`. Validated on startup (an invalid combination stops the host). Prices per model live in `Providers:Pricing` (D16, Slice 9).

### 6.2 Text-to-speech

```csharp
public sealed record SpeechRequest(DocumentLanguage Language, string Text, string Voice);
public sealed record SpeechResult(byte[] Audio, string ContentType, string Provider, string Model, string Voice);

public interface ITextToSpeechProvider
{
    string Name { get; }   // part of the clip cache key
    Task<SpeechResult> SynthesizeAsync(SpeechRequest request, CancellationToken ct);
}
```

- `SpeechService` normalises the text (trim, collapse whitespace; casing preserved), resolves the voice for the language from configuration, computes `CacheKey = SHA-256(provider | voice | language | normalisedText)`, returns the stored clip or calls the provider and stores the result. Whitespace variants share a clip; casing variants do not.
- Speed is not a provider parameter; the browser applies `playbackRate`.
- Same resilience ownership as explanations: the adapter wraps the whole operation (request and response handling) in at most two attempts, 30-second timeout per attempt, retrying only transient HTTP/network failures; there is no structured-output validation for audio beyond a non-empty body with the expected content type. `SpeechService` does not retry. Same failure and fake pattern; the fake returns a short valid silent MP3 so the frontend flow is exercisable without a key.
- Configuration (`SpeechOptions`): `Type`, `ApiKey`, `Region?`, `Voices` (`de` → voice id, `en` → voice id), `TimeoutSeconds`.
- Vendor (D19): Soniox, `POST https://tts-rt.soniox.com/tts` with `{ model, language, voice, audio_format: "mp3", text }` and a Bearer key, returning MP3 bytes; `SonioxSpeechProvider` uses a typed `HttpClient` without a retry handler. Transient: 408, 429, 5xx, network errors, timeouts; 400, 401, 402 (balance), 403 are final. A 200 without `audio/mpeg` content is a failure without retry. Model `tts-rt-v2`; voices per language are configuration and required when `Type = Soniox` (chosen by listening, never assumed).
- Storage (Slice 11): `AudioClip` also keeps `Model`, `LatencyMs`, and `CreatedByUserId` (set null when the user is deleted) so monthly usage (S16) can list speech; cache hits are recorded in `ai_cache_hits` with feature `speech`. Speech cost is not reported per call by Soniox, so it stays unknown in the usage page.
- Client: `SpeechPlayer` keeps the clip ids it has created, applies `playbackRate` (1.0 or 0.7, remembered in local storage) with `preservesPitch`, and stops the previous clip when a new one starts.

### 6.3 Feature availability

`GET /api/me` reports `features.explanations` and `features.speech`. A feature is available when its provider type is not `Fake`, or when the environment is `Development`. This keeps the UI honest on a deployment without keys.

## 6.4 Public demo mode (Slice 12)

`Demo:Enabled` (MVP_SPEC S17, D20) changes composition, not modules: a middleware in `Api/Demo` refuses non-`GET` API requests except sign-in, explanations, and speech with 403 `demo_read_only`; `IExplanationProvider` and `ITextToSpeechProvider` are replaced by stored-only implementations that always fail (the speech one keeps the warm-up provider's name, which is part of the clip key); a global fixed-window rate limiter partitions `/api` by client IP. `DemoWarmup` (`--demo-warmup`) uses the normal services with real providers to seed and pre-generate. The health endpoint reports applied migrations and answers 503 `migrations_pending` when the schema is behind the code.

## 7. API contract and client generation

The API is the contract between backend and frontend. It is documented by the generated OpenAPI file (`/openapi/v1.json` in development). The frontend generates TypeScript types from it with a script (`npm run api:types`) and commits the output, so a contract change shows up in a diff and CI fails if the committed types are stale. Endpoint shapes are specified in [MVP_SPEC.md](MVP_SPEC.md#6-user-stories-and-acceptance-criteria) and per slice in the implementation plan.

## 8. Authentication and ownership

- **Personal first version**: one password in configuration, cookie authentication built into ASP.NET Core (no ASP.NET Identity, no user table with credentials). `POST /api/auth/login` compares the password in constant time and issues a 30-day sliding cookie (`HttpOnly`, `Secure`, `SameSite=Lax`). Rate-limited with the built-in rate limiter.
- **Current user**: `ICurrentUser` exposes the user id, read from the cookie principal (`ClaimsCurrentUser` in `Api/Auth`). The password unlocks the single owner user (`SeededUser.Id`), which the development seed and the `--migrate` switch create. All module code depends only on `ICurrentUser`.
- **Fail closed**: the authorization fallback policy requires an authenticated user for every endpoint; only `/api/health`, `/api/auth/*`, the OpenAPI document (Development and Testing), and the SPA's static files are anonymous. A new endpoint is protected without any attribute. Unauthenticated API calls get `401` ProblemDetails with code `unauthenticated`, never a redirect.
- **Cookie keys**: the data-protection keys that sign the cookie are persisted to `Auth:KeysDirectory` when it is set (a volume in the container), so a redeploy does not sign the user out.
- **Rate limit**: login attempts are limited per client IP (`Auth:LoginPermitLimit`, default 5 per minute; `429` with code `rate_limited` and `Retry-After`). Behind the reverse proxy the client IP comes from `X-Forwarded-For`, trusted only from `ReverseProxy:KnownNetworks`.
- **Multi-user readiness without SaaS features**: every root entity has `UserId`, every query filters by it, and the seeded user is a real row. Adding real users later means replacing the login endpoint and seeding more `User` rows. No roles, no tenant abstractions, no admin UI.
- CSRF: the SPA and API are same-origin, CORS is **not** enabled for any origin, the cookie is `SameSite=Lax`, and all mutating endpoints require `Content-Type: application/json`, which cross-origin forms cannot send. The exceptions: `POST /api/auth/logout` takes no body, and the worst a cross-site request can do there is sign the user out, which is accepted; `POST /api/documents/epub` is multipart (which an HTML form can send cross-origin), so it additionally requires an `X-Requested-With` header, which a cross-origin form cannot set without a CORS preflight. If cross-origin API access is ever introduced, CSRF protection must be revisited (anti-forgery tokens or a custom-header requirement) before enabling CORS.

## 9. Testing strategy

| Level | Tooling | What it covers |
|---|---|---|
| Unit (`Core.Tests`) | xUnit, no database | text normalisation, section and sentence splitting rules for `de` and `en` (table-driven), headword normalisation, cache key stability, progress percentage, context capping, explanation output validation |
| Integration (`Api.Tests`) | xUnit, `WebApplicationFactory`, Testcontainers PostgreSQL, fake providers | every endpoint through HTTP against a real database: import → open → progress → save vocabulary → list; auth (401, login, rate limit); duplicate import 409; delete document keeps encounter snapshots; explanation caching (`cached: true` on second call, fake call count = 1) |
| Provider adapters | xUnit with hand-written JSON fixtures, `HttpMessageHandler` stub | request construction, response parsing, error mapping. No network. |
| Frontend | Jasmine/Karma or Vitest (whatever the Angular CLI version generates), only for logic worth testing: tokeniser, selection clamping, progress throttling, ProblemDetails mapping | components are not unit-tested for layout |
| End-to-end | none in the MVP | revisit when the reader flow stabilises |
| Evaluations (`evals/`) | console harness, not part of `dotnet test` (D17) | explanation quality per prompt version and model: deterministic checks plus a model-graded rubric; CI runs it against the fake only |

Testcontainers is used because the schema relies on PostgreSQL features (`jsonb`, partial unique index, `bytea`) and the tests must prove the migrations. The container is started once per test assembly.

## 10. Local development

- `compose.yaml` starts PostgreSQL with a named volume. Nothing else runs in Docker during development.
- Backend: `dotnet run --project src/AdaptiveReader.Api` on `http://localhost:5000` (the `https` launch profile serves `https://localhost:5001`); applies migrations and seeds the user plus the sample documents from `samples/` when the database is empty. The development password is `dev` (`appsettings.Development.json`); in Development the cookie is not marked `Secure` so that plain `http://localhost` works in every browser.
- Frontend: `npm start` in `web/` on `http://localhost:4200` with a proxy configuration that forwards `/api` to the backend, so the cookie is same-origin.
- Providers default to `Fake` in the `Development` environment; real keys go into `dotnet user-secrets`.
- Single `README` section "Run locally" with those three commands is part of the definition of done for the first slice.

## 11. Configuration and secrets

- `appsettings.json` holds non-secret defaults; `appsettings.Development.json` sets `Fake` providers and the local connection string.
- Secrets (`Auth:Password`, `Providers:Explanation:ApiKey`, `Providers:Speech:ApiKey`, production connection string) come from `dotnet user-secrets` locally and environment variables in Docker. A `.env.example` documents the variable names; `.env` is git-ignored.
- Options classes validated on startup (`ValidateOnStart`). A missing `Auth:Password` stops startup in every environment; Development gets the non-secret value `dev` from `appsettings.Development.json`, so in practice the check bites outside Development.
- No secret is ever logged; provider adapters log model, latency, and token counts, never the request text at `Information` level.

## 12. Observability

Built-in `ILogger` with structured logging (JSON console output in production). Every provider call logs provider, model, cache hit/miss, latency, and token counts under a request correlation id. `GET /api/health` checks the database. From Slice 9, provider calls are also traced and measured with OpenTelemetry (GenAI semantic conventions), exported over OTLP only when an endpoint is configured (D16); cost and usage reporting (S16) reads the database, not telemetry.

## 13. Deployment shape

- One container image built from a multi-stage Dockerfile: Angular build → .NET publish → runtime image serving `wwwroot` and `/api`.
- `compose.yaml` production profile (`prod`): a one-shot `migrate` service (the same image with `--migrate`: applies migrations, creates the owner user, exits), then `app` on `127.0.0.1:${APP_PORT}` with a volume for the cookie keys, plus `postgres` with its volume. The image runs as a non-root user. TLS termination is done by a reverse proxy in front (for example Caddy) that is outside this repository's scope; the app must run correctly behind a proxy (`ForwardedHeaders`).
- Backups: `pg_dump` on a cron job on the host; documented, not automated by the app.
- Any small VPS or a container-hosting PaaS fits. Nothing in the application assumes a specific cloud.

## 14. What this architecture deliberately does not prepare for

- No job or outbox table, no hosted background service: adaptation in Phase 2 will add a `Jobs` module then.
- No `Lexeme` table, no NLP library.
- No search index; `ILIKE` on headwords is enough for hundreds to a few thousand items.
- No caching layer outside PostgreSQL rows.
- No multi-provider routing; one chat backend is active per instance, chosen by configuration (D15).
- No event publishing between modules; modules call each other's classes directly.

Each later feature has an obvious insertion point (new module, new column, new table), which is the only kind of future-proofing this project does.
