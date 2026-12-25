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

**Consequences.** Adding users later = new login mechanism + more `User` rows; no data migration. Password rotation does not invalidate existing cookies; acceptable for a personal deployment and documented in the spec.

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

## D15. `Microsoft.Extensions.AI` inside the explanation adapter; OpenAI in production, Ollama locally

*Status: Accepted; the Ollama part is superseded by D18.*

**Decision.** The real explanation adapter in `Providers` implements the domain interface `IExplanationProvider` (unchanged, D8) on top of `Microsoft.Extensions.AI` `IChatClient`. Configuration selects one chat backend at startup: `OpenAI` for the deployed instance, `Ollama` for key-less local development with a real model. Text-to-speech uses OpenAI as well. A second cloud backend (Anthropic Claude) may be added later only to compare models in the evaluation report (D17), never for runtime routing.

**Reason.** `IChatClient` is the standard .NET abstraction for chat models: structured output, streaming, and usage data come through one API, and switching between a cloud and a local model is a registration change, not a second adapter. That makes the Ollama path almost free, which lets anyone who clones the repository see real explanations without a key. One vendor account covers chat and speech. The domain still knows nothing about any of this.

**Alternatives.** A vendor SDK called directly in the adapter (simpler, but OpenAI-only and a second adapter for Ollama). Semantic Kernel (planner, plugins, and memory abstractions the product does not need). Anthropic as the only backend (no speech API, so two vendors from day one).

**Consequences.** D8 stands: one domain interface, one adapter class, a fake in `Core`, selection by configuration. `Microsoft.Extensions.AI` packages are referenced only from `Providers`. As built (Slice 8), Ollama is reached through its OpenAI-compatible `/v1` endpoint with the same `Microsoft.Extensions.AI.OpenAI` client, so there is no second SDK; the OpenAI SDK's built-in retries are disabled so that the adapter's two-attempt policy is the only one. Stored `Provider` and `Model` values distinguish OpenAI from Ollama rows. Behaviour differences between backends (structured-output support of the local model) are handled by the adapter's existing validation and retry, and are made visible by the evaluation report.

## D16. OpenTelemetry for provider calls, added with the AI-quality slice

**Decision.** Slice 9 adds OpenTelemetry tracing and metrics around provider calls, using the GenAI semantic conventions (operation, model, token usage, latency, cache hit). Export is OTLP and happens only when an endpoint is configured; an optional `observability` compose profile runs a local trace viewer. Structured logging stays as it is. Estimated cost is stored on each generated row from a configured price table.

**Reason.** ARCHITECTURE §12 originally deferred OpenTelemetry until long-running adaptation work. Streaming explanations and the evaluation harness make provider latency, retries, token usage, and cost the main operational questions earlier than expected, and answering them from traces and from the database is part of what the project is meant to demonstrate. It is a library and an optional exporter, not a new deployed system.

**Alternatives.** Logs only (cannot show a request with its provider attempts as one trace). A hosted LLM-observability product (external account and data leaving the server for a single-user app).

**Consequences.** As built (Slice 9): model calls are wrapped with `Microsoft.Extensions.AI`'s `UseOpenTelemetry` (source `AdaptiveReader.AI.Chat`, prompt and output text not recorded); the service adds an `explanation` span and `adaptive_reader.*` metrics from `System.Diagnostics` in Core (source `AdaptiveReader.AI`); request tracing is limited to `/api`. Without an OTLP endpoint the production deployment is unchanged. The `ai-usage` endpoint (S16) reads the database, not telemetry, so cost reporting works without any collector.

## D17. Offline evaluation harness in .NET, committed reports

**Decision.** `evals/AdaptiveReader.Evals` is a console project that runs a versioned dataset of explanation cases through the real adapter (or the fake), applies deterministic checks and a versioned model-graded rubric, and writes a Markdown report to `evals/reports/`. CI runs it against the fake only; real-model runs are manual (`workflow_dispatch` with a secret, or locally with the author's key).

**Reason.** "The explanation is good" must be a measurable, repeatable claim, especially when changing the prompt version or the model. Keeping the harness in the same language and solution means it uses the production adapter and prompts, not a reimplementation, and the reports are reviewable in pull requests.

**Alternatives.** An external evaluation tool (promptfoo and similar; a second toolchain and duplicated prompts). Asserting model output in `dotnet test` (non-deterministic, costs money on every push).

**Consequences.** Every prompt-version bump comes with a new report. Datasets follow D13 (synthetic or provenance-noted public-domain text). The judge model's score is an aid, not ground truth; deterministic checks carry the pass/fail decision. A paid run needs a spending limit and a price for every model and the judge; a call is made only when its upper bound still fits into the limit (`evals/README.md`).

## D18. Paid models only; no local model

**Decision.** Explanations (and later speech) use paid API models with the author's key. The `Ollama` provider type, the `ollama` compose profile, and their documentation are removed. Development and tests without a key use the `Fake` provider. Supersedes the Ollama part of D15; `IChatClient` and the single OpenAI adapter stay.

**Reason.** The author will use paid models for real reading, so a local backend would be code, configuration, and documentation that the product never runs. The verification in Slice 8 also showed that a small local model (3B) does not follow the prompt well enough to judge explanation quality, and that the Ollama image (about 8 GB) is heavy for a small server.

**Alternatives.** Keep Ollama for key-less development (a real model without a key, but an unused second configuration path to maintain and document). A hosted free tier (still a key, and limits that make evaluations unreliable).

**Consequences.** Someone who clones the repository sees the fake explanations until they configure a key; the README says so. Evaluations (D17) run against paid models with the author's key and report their cost. `BaseUrl` stays as an optional setting for another OpenAI-compatible endpoint, which costs nothing to keep and is covered by a test.

## D19. OpenRouter for language models, Soniox for speech

**Decision.** Explanations (and any later language-model feature) use paid models through **OpenRouter**, reached with the same OpenAI-compatible adapter (`Type = OpenRouter`). Every request carries routing preferences: `require_parameters: true` (only providers that honour every parameter, so the JSON schema is never ignored silently) and `data_collection: "deny"` (no provider that logs for training); `zdr: true` (zero data retention) is a setting, off by default. The cost OpenRouter reports per call (`usage.cost`) is stored instead of an estimate; the price table remains the fallback. Text-to-speech in Slice 11 will use **Soniox** through a REST adapter, subject to a listening test of its German voices. Speech-to-text is not chosen until Phase 4 passes the usefulness filter. Free models are not used for tests (fakes are) or evaluations. Proposed by the author, reviewed in the conversation of 2026-12-16.

**Reason.** One key reaches models from several vendors, which is exactly what the evaluation harness needs to choose a model by measurements rather than by reputation, and it reports the real cost of each call. The OpenAI-compatible API means no new SDK and no new adapter. Soniox offers a plain `POST /tts` returning MP3 for German and English at a low price, which fits the cached, short-clip design of ARCHITECTURE §6.2.

**Alternatives.** OpenAI directly for chat and speech (one vendor, but one family of models to compare and a higher speech price). A free model for testing (rejected: tests must not call a network model, the free tier allows 50 requests a day without credits, while one evaluation run needs 88, free models change without notice, which breaks report comparability, and free providers are more likely to log the user's book texts). Anthropic or Google directly (each is one vendor again; both remain reachable through OpenRouter for comparison).

**Consequences.** Structured-output support varies per provider endpoint, so `require_parameters` is mandatory, and the adapter's validation and second attempt remain the safety net. An extra network hop and OpenRouter's top-up fee are accepted. Soniox has no .NET SDK; the Slice 11 adapter uses `HttpClient` with the same resilience rules as explanations. `Type = OpenAI` stays available for a direct OpenAI account. Evaluations take `OPENROUTER_API_KEY` from the environment or the repository secret of the same name.

## D20. The public demo answers only from storage

**Decision.** The portfolio demo is the production image with `Demo:Enabled=true`: read-only, entered without a password, sample texts only, and with providers that can only fail, so explanations and audio come exclusively from rows a one-off `--demo-warmup` run generated with real providers. A middleware refuses every write; `/api` is rate-limited per IP.

**Reason.** A reviewer should be able to tap a word and see a real explanation within seconds, but a public URL must never spend the author's money or accept other people's texts. Making the provider unable to answer is a stronger guarantee than a budget or a rate limit alone: no request path, including *Regenerate*, can reach a model.

**Alternatives.** A live demo with real providers and a spending cap (one leaked script empties the budget; texts typed by visitors would be stored). A video or GIF only (nothing to try). A separate demo build or branch (two things to keep in step).

**Consequences.** Only the planned selections are explained in the demo; the UI underlines them and explains a miss instead of offering a retry. The warm-up must run with the same speech provider and voices the demo is configured with. The author's own instance never enables the mode.
