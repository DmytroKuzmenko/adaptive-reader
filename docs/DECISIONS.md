# Decisions

Lightweight decision records for choices that shape the product or the architecture.
Add a record when a decision has real alternatives and consequences; do not add one for routine choices.

Format: **Decision · Reason · Alternatives considered · Consequences**. Status is *Accepted* unless noted.
Newer decisions go at the bottom. When a decision is reversed, keep the old record, mark it *Superseded by Dn*, and add a new one.

---

## D1. Modular monolith with three backend projects

**Decision.** One ASP.NET Core process. Three projects: `Api` (host), `Core` (modules, entities, EF Core, provider interfaces, fakes), `Providers` (real adapters for external AI and speech services). Modules inside `Core` are folders with an explicit allowed-reference table.

**Reason.** The MVP is a single-user reader. The only boundary that must be compiler-enforced is "the domain does not depend on vendor SDKs". Everything else is cheaper as folders.

**Alternatives.** Single project (no enforced provider boundary). Classic Clean Architecture with Domain / Application / Infrastructure / Presentation (more projects than there are reasons). Microservices (no deployment reason).

**Consequences.** Refactoring across modules is a normal in-process change. Vendor packages appear only in `Providers`. If a module ever needs its own deployment, the folder becomes a project first.

## D2. PostgreSQL as the only store

**Decision.** PostgreSQL holds deterministic state, stored AI output, and the TTS audio cache.

**Reason.** One user, tens of thousands of rows, a few hundred small audio clips per month. `jsonb`, partial unique indexes, and `bytea` cover every requirement without a second system.

**Alternatives.** Object storage for audio (an extra credential and deployment piece for kilobytes). Redis for explanation caching (the cache must survive restarts and carry metadata anyway, so it is a table). SQLite (fine for one user, but Testcontainers, `jsonb`, and the production path all favour PostgreSQL).

**Consequences.** Backups are `pg_dump`. Moving audio to object storage later is a change inside the Speech module.

## D3. EF Core used directly, no repository layer

**Decision.** Module classes and endpoints use `AppDbContext` directly. No generic repository, no unit-of-work abstraction, no specification pattern.

**Reason.** EF Core already is the repository and unit of work. A wrapper would hide the query capabilities that matter (projections, `Include`, tracking) and add nothing testable, because integration tests run against a real database.

**Alternatives.** Repository interfaces per aggregate (adds indirection, invites in-memory fakes that do not behave like PostgreSQL).

**Consequences.** Tests that touch data are integration tests with Testcontainers. Logic that should be unit-tested must be written as pure functions or classes without a `DbContext` dependency (splitters, normalisers, calculators).

## D4. Document representation: immutable text, sections, stored sentences

**Decision.** A document stores its normalised original text and is split at import into ordered sections and stored sentences with a paragraph index. Text is immutable after import (title excepted). Splitting is rule-based and allowed to be imperfect, but must be lossless.

**Reason.** Sentence ids are the anchor for reading position, encounters, explanations, and audio. Stored rows are stable when the splitter improves; offset-based addressing would shift. Editing text after import would invalidate every anchor; delete and re-import is the honest alternative.

**Alternatives.** Store only raw text and compute sentences on the fly (unstable ids). Store offsets (fragile). Paragraph table (nothing references paragraphs). NLP sentence segmenter (dependency and language-model weight for a marginal gain).

**Consequences.** Roughly ten thousand sentence rows per novel. A future re-segmentation feature would create a new document version rather than rewriting rows in place. Segmentation mistakes are a known, accepted class of bugs fixed by adding rules and tests.

## D5. Vocabulary representation: user-confirmed headword, no lexeme table

**Decision.** `VocabularyItem` is identified by (user, language, normalised headword). The headword defaults to the surface form, may be suggested by the explanation, and is confirmed by the user. Statuses are `Learning` and `Known`; absence means unknown. Phrases are items with spaces. Encounters link items to sentences and snapshot the sentence text and document title.

**Reason.** There is no reliable German lemmatiser available cheaply in .NET, and the MVP must not become a linguistics project. A string the user controls is deterministic and good enough for "have I saved this before?". Snapshots keep learning history when documents are deleted.

**Alternatives.** `Lexeme` + `UserWordState` as in the vision (needs lemma and part of speech to be meaningful, which nothing produces yet). Surface-form-only keys (splits `ging` and `gehen` into unrelated items forever). Trusting the AI lemma automatically (probabilistic output becoming state).

**Consequences.** Later phases can add a `Lexeme` table and a nullable `LexemeId` on items without touching encounters. Merging two items is a manual operation for now (409 on collision). Automatic encounter detection is a new `Source` column, not a new model.

## D6. Single-password cookie authentication with real ownership columns

**Decision.** One configured password, ASP.NET Core cookie authentication, a seeded `User` row, and `UserId` on every aggregate root. `ICurrentUser` is the only way code learns who is acting.

**Reason.** The app will be exposed on the internet so the author can read on a phone, and it calls paid APIs, so it needs a lock. It has one user, so it does not need Identity, registration, or password reset. Ownership columns cost nothing now and prevent a schema rewrite when a second user appears.

**Alternatives.** No auth (unsafe once deployed). ASP.NET Core Identity (a dozen tables and flows for one user). External OIDC (an extra provider and setup for no current benefit).

**Consequences.** Adding users later = new login mechanism + more `User` rows; no data migration. *(Revised by D15: password rotation now invalidates existing cookies.)*

## D7. AI output is stored, versioned, and never authoritative

**Decision.** Every explanation belongs to the sentence it was requested for and is stored with provider, model, prompt version, token usage, latency, and the exact context. Requests are served from storage when the cache key matches (sentence id, kind, explanation language, prompt version, normalised selection). Explanations are sentence-local: they are deleted with their sentence, and an identical sentence in another document generates its own. Provider output never writes deterministic tables; only explicit user actions copy values.

**Reason.** Explanations are expensive and repeated (the same word in the same sentence gets tapped again). A sentence-local key is the simplest identity that serves this, needs no global cache abstraction, and has obvious lifecycle rules. Metadata makes regeneration and debugging possible and makes "which prompt produced this?" answerable. Keeping AI output out of deterministic state is the central engineering principle of the project.

**Alternatives.** Regenerate every time (cost, latency, non-reproducible). Content-based cache shared across documents (more hits after re-import, but a second identity model and unclear deletion semantics; rejected for the MVP). Include the model in the key (a model upgrade would invalidate everything; a `regenerate` flag serves that need on demand).

**Consequences.** Bumping `PromptVersion` is the way to invalidate. Old rows remain as history. The same rules apply to any future generated artefact (adapted passages, review texts).

## D8. One real provider each for explanations and speech, behind domain interfaces

**Decision.** `IExplanationProvider` and `ITextToSpeechProvider` are defined in `Core` in domain terms. Exactly one real implementation each lives in `Providers`; a fake lives in `Core`. Provider selection is configuration at startup, not runtime routing.

**Reason.** The domain must not depend on a vendor, but supporting several vendors before one workflow is proven is speculative work. A fake provider is required anyway for tests and key-less development.

**Alternatives.** Vendor SDK types used directly in services (lock-in and untestable). A generic multi-provider abstraction layer (an AI platform, explicitly out of scope). Browser speech synthesis instead of server TTS (free, but lower quality and no caching story; kept as a possible fallback).

**Consequences.** Swapping vendors is a new class in `Providers` and a configuration change. Stored `Provider`/`Model` values make mixed histories readable.

## D9. Synchronous processing, no background workers

**Decision.** Import, segmentation, explanation, and TTS run inside the HTTP request with timeouts. No hosted services, queues, or job tables in the MVP.

**Reason.** Segmenting a novel takes well under a second. A single explanation or a sentence of audio takes a few seconds, which a loading indicator handles. Background infrastructure without a long-running operation is complexity without a user.

**Alternatives.** Job table plus hosted service from the start (the vision mentions it, but nothing in the MVP is long-running).

**Consequences.** Revisit when Phase 2 adaptation of whole sections arrives or when any request regularly exceeds ~10 seconds. The insertion point is a `Jobs` module and a hosted service; endpoints then return a job id instead of a result.

## D10. Minimal APIs with ProblemDetails, OpenAPI-derived frontend types

**Decision.** Endpoints are minimal APIs grouped per module. Errors are RFC 9457 ProblemDetails with a stable `code`. The frontend generates TypeScript types from the OpenAPI document and commits them.

**Reason.** Minimal APIs are the current default in ASP.NET Core and keep endpoints thin. Stable error codes let the UI react without parsing messages. Generated types make contract drift visible in diffs and CI.

**Alternatives.** Controllers (fine, but more ceremony for the same result). Hand-written TypeScript models (drift silently). A full generated client with its own HTTP layer (heavier than needed; thin services over Angular `HttpClient` are enough).

**Consequences.** Changing a response shape means regenerating types in the same change; CI checks that the committed types match.

## D11. Angular standalone components, signals, Angular Material, API-served SPA

**Decision.** Angular with standalone components and signal-based state; Angular Material only for interaction-heavy widgets (bottom sheet, dialogs, form fields); custom CSS for the reader. In production the API serves the built SPA.

**Reason.** The reading surface needs full control over layout and selection; Material is used where mobile interaction patterns are hard to get right. Signals avoid a state library for an app with a handful of screens. One deployable unit keeps cookies same-origin and deployment trivial.

**Alternatives.** NgRx (unjustified state complexity). Separate static hosting for the SPA (cross-origin cookies and CORS for no benefit). A different UI library (no strong reason either way; Material is the least surprising choice in an Angular project).

**Consequences.** One Dockerfile builds both. Reader styling is owned by the project, not a library.

## D12. Testcontainers PostgreSQL for integration tests; no in-memory database

**Decision.** Integration tests run against a real PostgreSQL in a container through `WebApplicationFactory`, with fake providers. The EF in-memory provider is not used.

**Reason.** The schema uses `jsonb`, partial unique indexes, cascade rules, and migrations that must be proven. In-memory providers hide exactly those bugs.

**Alternatives.** SQLite in-memory (different SQL dialect, different constraints). Shared developer database (non-hermetic).

**Consequences.** CI needs Docker. Test assemblies start one container and reuse it; each test cleans or isolates its data.

## D13. Sample and test texts are public-domain or synthetic

**Decision.** `samples/` and test fixtures contain only short synthetic sentences or texts with an explicit provenance note naming the source and its public-domain or licence status (for example a Project Gutenberg edition or another source that states the licence). An author's death year alone is not sufficient evidence. User-imported text is never committed.

**Reason.** The reader will be used with copyrighted material; the repository must not redistribute it.

**Consequences.** Every non-synthetic sample file carries a source note with the origin and licence statement. Reviewers reject fixtures without it.

## D14. Single application container plus PostgreSQL, TLS by an external proxy

**Decision.** Production is `compose.yaml` with `app` and `postgres`; a reverse proxy outside the repository terminates TLS. Migrations run via a `--migrate` switch of the same binary.

**Reason.** One user, one small VPS. The application should be indifferent to where it runs.

**Alternatives.** Kubernetes, managed PaaS with buildpacks (both fine later; neither is a requirement).

**Consequences.** The app honours forwarded headers. Backups are a host cron job with `pg_dump`.

## D15. Session stamp, login limiter counts all attempts, deny-by-default authorization

**Decision.** (1) The auth cookie carries a stamp derived (HMAC) from the configured password and the cookie is rejected when the stamp no longer matches, so changing the password ends every session. This supersedes the "rotation does not invalidate cookies" consequence of D6. (2) The login rate limit is the built-in fixed-window limiter, 5 requests per minute per client IP, and it counts every login request, not only failures. (3) Authorization uses a fallback policy that requires an authenticated user, plus explicit `RequireAuthorization()` on every API group; only health, login, logout, the SPA shell and static files are anonymous.

**Reason.** The app will be on the internet, and cookies are stateless tickets that cannot be revoked one by one, so rotating the password must be a working kill switch; a few lines give that without a session table. The built-in limiter runs before the endpoint, so it cannot know whether the password was right; with one user and a 5-per-minute budget, counting all attempts is simpler, stricter, and indistinguishable in practice (the spec says "attempts"). A fallback policy makes forgetting an annotation fail closed instead of open.

**Alternatives.** Server-side session table (a new table and cleanup for one user). Counting only failed attempts with custom limiter code (more code, same protection). ASP.NET Identity security stamps (Identity is rejected in D6). Relying on per-endpoint annotations only (a missed one is an open endpoint).

**Consequences.** A leaked password is fixed by changing it. A copied cookie still works until expiry or rotation (documented). Anonymous requests to unknown or missing paths get 401 rather than 404, which also hides which routes exist. An integration test enumerates the endpoint table so new routes cannot be added unprotected by accident.

## D16. Forwarded headers only from configured proxies; compose pins the proxy network

**Decision.** `X-Forwarded-For` and `X-Forwarded-Proto` are honoured only from addresses in `ForwardedHeaders:KnownProxies` / `ForwardedHeaders:KnownNetworks`, one hop. With neither configured they are ignored and a warning is logged. The compose `prod` profile gives its network a fixed, configurable subnet (`APP_SUBNET`) and trusts that subnet, because a reverse proxy on the host reaches the loopback-published port from the network's gateway address. Both ports are published on `127.0.0.1` only.

**Reason.** The client IP drives the login limiter and logs, and the scheme drives the `Secure` cookie; both must be right behind TLS termination, but blindly trusting forwarded headers lets any client choose its own IP and escape the limiter.

**Alternatives.** `ForwardedHeaders` with the framework defaults (loopback only: does not match Docker's gateway address). Trusting all proxies (spoofable). Terminating TLS in the app (certificate management inside the app for one user; D14 keeps TLS outside).

**Consequences.** Deployments must keep the app reachable only through the proxy and put the proxy on the trusted network; a mismatch degrades safely to a single shared rate-limit bucket plus a startup warning, never to trusting arbitrary headers. Changing the subnet in `.env` changes the trusted range with it.

## D17. Production database changes are an explicit `--migrate` step

**Decision.** The same binary exposes `--migrate`: apply migrations, create the single user row if missing, never import sample documents, require no password, exit 0/1. Production never migrates on startup; it only logs a warning when migrations are pending. Development and tests still migrate and seed on start.

**Reason.** Schema changes are the one operation in this deployment that can lose data, so they should be a deliberate step taken after a backup, not a side effect of restarting a container. The single user row must exist for login to work, and creating it in the same step keeps first install to one command without exposing the development sample seeder.

**Alternatives.** Migrate on every start (convenient, but an unreviewed destructive migration runs on any restart). A separate migrator image or compose service (a second artifact for one command). SQL scripts (EF can generate them, but two code paths to keep consistent).

**Consequences.** First install and every update run `docker compose --profile prod run --rm app --migrate` ([DEPLOYMENT.md](DEPLOYMENT.md)). Forgetting it yields a startup warning and `503 not_initialized` at login rather than silent schema changes.
