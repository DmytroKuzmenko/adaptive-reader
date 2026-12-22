# Implementation Plan

Vertical slices for building the MVP in [MVP_SPEC.md](MVP_SPEC.md) on the architecture in [ARCHITECTURE.md](ARCHITECTURE.md).
Each slice ends with a runnable repository and a user-visible result. A Claude Code session should implement **one slice at a time**, in order, and stop.

Status legend: ☐ not started · ◐ in progress · ☑ done. Update the checkbox when a slice is merged.

> **Status (2026-11-04):** Slices 1–4 are merged into `main` (merge commit `80440356e1a9b29490e09d7887cd42da354df515` of PR #5; CI green on `main`) after local verification of the migrations and a 360px browser run. The alternative Slice 3 backend (PR #3) is closed as superseded. Slice 5 is next. See [CLOUD_HANDOFF-2026-11-04.md](CLOUD_HANDOFF-2026-11-04.md) for the evidence, the remaining branch cleanup, and the open items.
>
> **Re-plan (2026-12-10):** the remaining slices were reordered and extended so that the app becomes usable for reading real books early (EPUB import, Slice 6) and the AI work reaches a demonstrable, measured state by Slice 9 (streaming structured explanations, cost and telemetry, an evaluation report). The vocabulary page moved after the AI slices; pronunciation and polish follow; Slice 12 adds a read-only public demo mode. Old → new numbering: 5→5, *new*→6, 6→7, 8→8, *new*→9, 7→10, 9→11, 10→12. Decisions: D15–D17. Story-level changes: MVP_SPEC S1a and S12.

## Definition of done for every slice

- `dotnet build` and `dotnet test` pass; `npm run build` and `npm test` pass (from the slice that introduces the frontend).
- CI is green.
- The "Run locally" instructions in `README.md` still work unchanged, or were updated in the same change.
- New behaviour is covered by the tests named in the slice.
- No provider is called in tests; fakes only.
- Any deviation from `MVP_SPEC.md` or `ARCHITECTURE.md` is written back into those documents (and `DECISIONS.md` if it is a decision) in the same change.
- No secrets, no copyrighted text, no unrelated refactoring.

---

## Slice 1 ☑ Backend walking skeleton: the sample document exists and can be fetched

**User-visible outcome.** `curl` (or the OpenAPI page) lists one seeded German and one seeded English public-domain document and returns a section with its sentences. Database runs in Docker. CI runs tests.

**Backend.**
- Solution with `src/AdaptiveReader.Api`, `src/AdaptiveReader.Core`, `src/AdaptiveReader.Providers` (empty apart from a placeholder namespace), `tests/AdaptiveReader.Core.Tests`, `tests/AdaptiveReader.Api.Tests`. Current .NET LTS, nullable and analyzers on, `Directory.Build.props`, `.editorconfig`.
- `Users` module: `User` entity, `ICurrentUser` with a `SeededCurrentUser` implementation returning the fixed seeded user id.
- `Library` module: `Document`, `Section`, `Sentence`, `DocumentLanguage`; `TextNormalizer`, `SectionSplitter`, `SentenceSplitter`, `DocumentImporter` (pure logic producing entities from text).
- `Persistence`: `AppDbContext`, configurations, first migration for `User`, `Document`, `Section`, `Sentence`.
- Startup: apply migrations in Development; seed the user and the documents from `samples/` when the database is empty.
- Endpoints: `GET /api/health`, `GET /api/documents`, `GET /api/documents/{id}`, `GET /api/documents/{id}/sections/{sectionId}` (without progress and encounters yet). ProblemDetails with `code`. OpenAPI in Development.
- Structured logging configured.

**Frontend.** None.

**Database.** Migration 1: `users`, `documents`, `sections`, `sentences` with the indexes from ARCHITECTURE §4.

**Tests.**
- Unit: normalisation; section splitting (headings, `Chapter N`, no headings, empty sections dropped); sentence splitting table for `de` and `en` including abbreviations, quotes, numbers, ordinals; losslessness property (sentences joined with single spaces equal the canonical paragraph text as defined in MVP_SPEC S3).
- Integration: Testcontainers fixture; `GET /api/documents` returns the seeded documents; section endpoint returns ordered sentences; unknown id → 404.

**Acceptance criteria.**
- `docker compose up -d` then `dotnet run --project src/AdaptiveReader.Api` starts with an empty database and seeds two documents.
- `GET /api/documents/{id}/sections/{sectionId}` returns sentences with `order`, `paragraphIndex`, `text` matching MVP_SPEC S2–S4.
- `.github/workflows/ci.yml` builds and runs both test projects on push and pull request.
- `README.md` has a "Run locally" section with the exact commands.

**Depends on.** Nothing.

---

## Slice 2 ☑ Angular reader shows the sample documents

**User-visible outcome.** Open `http://localhost:4200`, see the library list, open a document, read a section on a phone-sized viewport, move between sections.

**Backend.** None beyond serving OpenAPI. Ensure every non-synthetic file in `samples/` has a provenance note with source and licence status.

**Frontend.**
- Angular workspace in `web/` (standalone, signals, Angular Material, strict TypeScript), dev proxy for `/api`.
- `core/api`: OpenAPI-derived types (`npm run api:types`), thin `DocumentsApi` service; ProblemDetails mapping.
- `features/library`: list with title, language, word count.
- `features/reader`: route `/read/:documentId/:sectionId`, paragraph and sentence rendering, top bar, previous/next section, table of contents, font-size setting in local storage.

**Database.** None.

**Tests.** Frontend unit test for the ProblemDetails mapper; CI extended with `npm ci`, `npm run build`, `npm test`, and a check that committed API types are up to date.

**Acceptance criteria.**
- MVP_SPEC S6 layout rules hold at 360 px width (checked manually with the browser dev tools; note it in the PR).
- Section navigation and table of contents work (S7 without the saved-position rule).
- No horizontal scrolling on the reader page.

**Depends on.** Slice 1.

**Status.** Implemented, awaiting merge (PR stacked on Slice 1). Deviation: the API types come from a committed OpenAPI snapshot (`web/openapi/v1.json`, verified by an Api.Tests snapshot test) instead of a running server; `npm run api:types` generates `schema.d.ts` from it. The API now rejects numbers sent as JSON strings. Pending manual check: the 360 px layout and no-horizontal-scroll criterion in browser dev tools, desktop Chrome and a real phone.

---

## Slice 3 ☑ Paste a text and open it from the library

**User-visible outcome.** *Add text* form: paste, choose language, edit title, save; the document opens in the reader; it appears in the library; it can be renamed and deleted.

**Backend.**
- `POST /api/documents` using `DocumentImporter`; validation and error codes from S1; duplicate detection by `ContentHash` → 409 with existing id.
- `PATCH /api/documents/{id}` (title), `DELETE /api/documents/{id}`.

**Frontend.** Import page with validation messages; 409 handling that offers to open the existing document; rename dialog; delete with confirmation.

**Database.** No new tables (`ContentHash` and unique index exist from Slice 1).

**Tests.**
- Integration: import → 201 and the document appears in the list; empty text → 400; too long → 400; duplicate → 409 with id; rename; delete removes sections and sentences; other user's document (second seeded user in the test database) → 404.

**Acceptance criteria.** S1, S2, S3, S5 fully; S4 except progress and encounters.

**Depends on.** Slice 2.

---

## Slice 4 ☑ Reading position is saved and restored

**User-visible outcome.** Scroll, close the tab, reopen the document: the reader returns to the same sentence. The library shows a percentage and a *Continue* action.

**Backend.**
- `Reading` module: `ReadingProgress`, `ProgressCalculator`.
- `PUT /api/documents/{id}/progress`; document and list endpoints include progress; list ordering by `ReadingProgress.UpdatedAt` with fallback to `CreatedAt`. No `GET` endpoint mutates state.

**Frontend.** `IntersectionObserver`-based tracker with a 2-second throttle and flush on `visibilitychange`; restore on open and an immediate progress `PUT` when a section is opened; `Continue` in the library; `/read/:documentId` redirect rule.

**Database.** Migration 2: `reading_progress`.

**Tests.**
- Unit: percentage calculation across sections.
- Integration: progress upsert, validation of sentence/section membership (400), list ordering by progress `updatedAt` with `createdAt` fallback, percent in the list, `GET /api/documents/{id}` leaves the database unchanged.
- Frontend unit: throttle/flush logic.

**Acceptance criteria.** S7 and S8 in full.

**Status.** Implemented, awaiting merge (stacked on Slice 3). Notes: migration 2 (`AddReadingProgress`) is hand-written without a Designer file because no .NET SDK was available when it was written; the model snapshot is updated and an integration test fails if migrations and model disagree. Progress `PUT`s use `fetch` with `keepalive` so they survive the page being hidden. Pending manual check: scroll/restore behaviour in a real browser (IntersectionObserver is not available in the unit-test environment, so the tracker's DOM wiring is not unit-tested).

**Depends on.** Slice 3.

---

## Slice 5 ☑ Login and a deployable container

**User-visible outcome.** The app asks for a password. It can be deployed with `docker compose` to a VPS and used on a phone as a plain reader with progress. This is the first slice the author can use daily.

**Backend.**
- Cookie authentication, `POST /api/auth/login`, `POST /api/auth/logout`, rate limiting on login, `ICurrentUser` backed by the cookie principal (replaces `SeededCurrentUser` outside tests), `GET /api/me` (without features yet), `PUT /api/me/settings`.
- Options validation: password required outside Development.
- `--migrate` command-line switch; forwarded-headers support; SPA static file hosting.

**Frontend.** Login page, auth guard, 401 interceptor → login, logout action, settings page for explanation language.

**Database.** No new tables (`User.ExplanationLanguage` exists from Slice 1).

**Infrastructure.** Multi-stage `Dockerfile`; `compose.yaml` gains an `app` service under a `prod` profile; `.env.example`; README deployment section (compose, migrate, reverse proxy note, backup note).

**Tests.**
- Integration: 401 without cookie; login success and failure; rate limit returns 429 after 5 attempts; authenticated flow through the existing endpoints; settings update.

**Acceptance criteria.** S14 in full, S15 without `features`. `docker compose --profile prod up` serves the SPA and API on one port.

**Status.** Implemented on branch `slice-5-auth-deploy` (stacked on the 2026-12-10 re-plan). Notes:
- The fallback authorization policy makes every endpoint require the cookie unless it opts out (health, `/api/auth/*`, OpenAPI in Development/Testing, SPA files). `SeededCurrentUser` and the fail-closed startup guard are gone; `ClaimsCurrentUser` reads the cookie principal and the password unlocks the owner user (`SeededUser.Id`), created by the development seed and by `--migrate` (`DatabaseMigrator`).
- `Auth:Password` is validated on start in every environment; Development uses the non-secret `dev` from `appsettings.Development.json`. Cookie keys persist to `Auth:KeysDirectory` (a volume in the image), so redeploys keep the session. The integration tests share one key directory and sign in once (`ApiFixture.CreateClient`), the rate-limit test uses its own host with the default limit.
- Forwarded headers are trusted from `ReverseProxy:KnownNetworks` (comma-separated allowed). The compose default covers all private ranges because Docker's bridge subnet differs per host (on the verification machine it was `192.168.0.0/20`, not `172.16.0.0/12`); safe because the app port is bound to `127.0.0.1`.
- Verified locally: `dotnet test` (Core 142, Api 96) and `npm test` (66) green; `docker compose --profile prod up -d --build` on an empty database ran `migrate`, served the SPA and API on one port, returned 401 ProblemDetails without a cookie, kept the session across `--force-recreate app`, and limited the sixth login per forwarded client IP; a Playwright run at 360 px covered redirect to login with `returnUrl`, wrong password, sign in, settings change persisted across reload, logout. A host without `Auth:Password` exits with a message naming it.
- New error codes: `invalid_credentials`, `unauthenticated`, `rate_limited`, `invalid_explanation_language`, `user_not_found`. CI gained a job that builds the production image.

**Depends on.** Slice 4.

---

## Slice 6 ☑ Import an EPUB book

**User-visible outcome.** On the import page the reader can choose an `.epub` file instead of pasting text. The book appears in the library with its title and one section per chapter, and reads exactly like a pasted text. This is what makes the app usable for reading real books.

**Backend.**
- `EpubConverter` in the `Library` module (pure logic): EPUB → canonical import text as defined in MVP_SPEC S1a (spine order, one `# <chapter title>` line per chapter, block elements → paragraphs, inline markup dropped). The converted text then goes through the existing `DocumentImporter` unchanged, so normalisation, section splitting (S2), sentence splitting (S3), word count, and duplicate detection behave exactly as for pasted text.
- `POST /api/documents/epub` (multipart: `file`, `language`, optional `title`). Synchronous, as D9 allows: parsing and segmenting a novel takes well under a second.
- EPUB parsing: either a maintained EPUB reader package in `Core` or `System.IO.Compression` plus the OPF/NCX/nav documents; the choice and its reason are written into this slice's status note. No other new dependency.
- New error codes in `ErrorCodes`: `epub_invalid` (not a readable EPUB, DRM-protected, no spine), `file_too_large`.

**Frontend.** Import page gets a *Paste text* / *EPUB file* toggle; file input accepting `.epub`; language preselected from the book metadata when it is `de` or `en`, otherwise the user chooses; the 409 duplicate flow is reused.

**Database.** None. An imported EPUB is an ordinary `Document`; the file itself is not stored.

**Samples.** One public-domain EPUB generated for tests from the existing synthetic or provenance-noted sample text (D13); no downloaded book is committed.

**Tests.**
- Unit: conversion of a minimal hand-built EPUB (spine order, chapter titles from nav/NCX and from the first heading as fallback, nested inline markup, `<br>`, empty chapters dropped, footnote links stripped, non-text items ignored); conversion output passes the losslessness property of S3 after import.
- Integration: upload a test EPUB → 201 with the expected section count; same book twice → 409 with the existing id; same text pasted and uploaded → 409; corrupt zip → 400 `epub_invalid`; file over the limit → 400 `file_too_large`; wrong language value → 400.

**Acceptance criteria.** S1a in full. A full-length public-domain novel downloaded locally (not committed) imports and opens on a phone; this manual check is recorded in the status note.

**Status.** Implemented on branch `slice-6-epub-import` (stacked on Slice 5). Notes:
- Parsing choice: container, package, nav/NCX, and encryption are read with `System.IO.Compression` and `System.Xml` (DTD processing off, no resolver); chapter content is parsed with **HtmlAgilityPack** in `Core`, because real EPUB chapters are often not well-formed XML (named HTML entities such as `&nbsp;`, unclosed tags), which a strict XML reader rejects. No other dependency.
- Real books changed the design during the slice. Project Gutenberg's *Die Verwandlung* keeps all chapters in one file with fragment links in the table of contents, so sections are split at targeted element ids rather than per file. *Effi Briest* is a converted plain-text edition without headings or a table of contents and marks chapters as `Erstes Kapitel`; S2 gained the German ordinal chapter-line rule, which applies to pasted text too. MVP_SPEC S1a now spells out these rules.
- The upload reads the form itself (instead of parameter binding) so that an oversized body is `413 file_too_large`, and requires `X-Requested-With` because multipart can be posted cross-origin (ARCHITECTURE §8). Language is optional and falls back to the book's `dc:language`, which avoids parsing the EPUB in the browser.
- Manual check (books downloaded from gutenberg.org into a scratch directory, not committed) on the production compose stack: *Die Verwandlung* (#22367) → 6 sections incl. I., II., III.; *Effi Briest* (#5323) → 38 sections incl. 36 chapters; *Pride and Prejudice* (#1342, no-images edition) → 64 sections, 130,169 words, imported in about 1.2 s, largest section served in 5 ms; the illustrated edition (24.8 MB) → 400 `file_too_large`; re-upload → 409 and the UI offers the existing document. Playwright at 360 px: EPUB mode of the import page, duplicate message, the book opens in the reader.
- Tests: Core 175 (converter: spine order, nav and NCX titles, fragment-based sections, heading de-duplication, inline markup, entities, soft hyphens, footnote refs, ignored content, invalid and DRM files, XXE, zip bomb, path resolution), Api 110 (upload, metadata language and title, duplicates both ways, invalid file, size limits 400/413, CSRF header, 401), web 70 (EPUB mode).
- New error codes: `epub_invalid`, `file_too_large`, `csrf_header_missing`.

**Depends on.** Slice 5.

---

## Slice 7 ☑ Select a word or phrase and save it to Learning

**User-visible outcome.** Tap a word or select a phrase in a sentence, an action sheet appears, *Save to Learning* stores the item with its sentence, the saved surface form is marked in the text, and the button shows *Saved* afterwards.

**Backend.**
- `Vocabulary` module: `VocabularyItem`, `WordEncounter`, `VocabularyStatus`, `HeadwordNormalizer`, `VocabularyService` (upsert item, create/update encounter with snapshots).
- `POST /api/vocabulary`; section endpoint returns `encounters` for the section.

**Frontend.** Tokeniser, tap and native-selection handling with clamping to one sentence, action sheet (bottom sheet on mobile), save dialog with editable headword and note, encounter marks in the reader.

**Database.** Migration: `vocabulary_items`, `word_encounters` with unique and partial indexes; set-null foreign keys to sentences and documents.

**Tests.**
- Unit: headword normalisation; tokeniser (frontend); selection clamping (frontend).
- Integration: save creates item and encounter; second save of the same headword from another sentence reuses the item; same sentence twice does not duplicate; surface form not in sentence → 400; language mismatch → 400; deleting the document nulls `sentenceId` and keeps snapshots; section payload includes encounters.

**Acceptance criteria.** S9 (word and phrase; sentence selection arrives in Slice 8), S10, and the reader-marking rule of S11.

**Status.** Implemented on branch `slice-7-save-vocabulary` (stacked on Slice 6). Notes:
- `VocabularyService` in `Core/Vocabulary` owns the S10 rules; a unique-index conflict from a concurrent save (double tap) is retried once and then reuses the row, which an integration test with four parallel saves covers. Migration `AddVocabulary` was generated with `dotnet ef` (with its Designer file).
- The section payload's `encounters` come from `word_encounters.SectionId` (indexed) joined to the user's items.
- The reader renders each sentence as token and gap segments with `data-start` offsets, so a tap maps to a token and a native selection maps to sentence offsets without measuring text. Tokeniser, marking, and selection expansion/clamping are pure functions with unit tests; the DOM offset logic is tested in jsdom. The concatenated segments equal the sentence text, so progress tracking is unaffected.
- *Saved* is disabled until the vocabulary item page exists (Slice 10); *Explain* and *Listen* arrive with Slices 8 and 11. MVP_SPEC S9–S11 record this and the error codes.
- Manual check on the production compose stack with Playwright emulating a Pixel 7: tap on `erwachte` in *Die Verwandlung* → sheet → dialog → headword `erwachen` with a note → saved and underlined; a native selection inside one sentence → sheet shows `unruhigen Träumen`; after reload the mark comes from the server; tapping an already saved form shows *Saved*. Still to check by hand on real iOS Safari and Android Chrome: phrase selection with touch handles (S9 *validate through usage*). One screenshot showed the note field label overlapping typed text, probably caught mid-animation; worth a look on a device.
- Tests: Core 189 (headword normalisation), Api 118 (save, reuse across sentences and casing, same sentence updates the note, phrase, every validation code, other user's sentence 404, document deletion keeps snapshots, concurrent saves, section encounters), web 87 (tokeniser, marking, selection expansion and clamping, tap mapping, sheet → dialog → save → mark, *Saved* state).
- New error codes: `sentence_not_found`, `invalid_headword`, `invalid_surface_form`, `note_too_long`, `surface_form_not_in_sentence`, `language_mismatch`.

**Depends on.** Slice 6.

---

## Slice 8 ☑ Contextual explanation: structured, streamed, cached

**User-visible outcome.** *Explain* on a word, phrase, or sentence shows a structured explanation in the reader; the fields appear progressively while the model is still writing. The same selection in the same sentence is instant the second time. *Save to Learning* from the explanation prefills headword and note. Sentence selection (long press) is added. Explanations are written in the user's explanation language (S15); the author uses Russian, the demo uses English.

**Backend.**
- `Explanations` module: contracts from ARCHITECTURE §6.1, `ExplanationPrompts` v1, `ExplanationCacheKey`, `GeneratedExplanation`, `ExplanationService` (context building with the 2,000-character cap, lookup, validation, storage, `regenerate`), `FakeExplanationProvider` (also streams its canned result in several chunks).
- `POST /api/explanations` (complete JSON) and `POST /api/explanations/stream` (Server-Sent Events, same request body and the same caching/storage semantics, event contract in MVP_SPEC S12). `GET /api/me` gains `features`.
- Step 2 of the slice: the real adapter in `Providers`, built on `Microsoft.Extensions.AI` `IChatClient` (D15). One adapter class implements `IExplanationProvider`; configuration selects `Fake` or `OpenAI` (a paid model; D18). The adapter owns the resilience policy around the whole operation (max two attempts, 30 s per attempt, retry only on transient HTTP/network failure or invalid structured output; no separate `HttpClient` retry handler), requests JSON-schema structured output, captures token usage and the model from the response, and validates options on startup. Behind `Providers:Explanation:Type`.

**Frontend.** Explanation panel in the action-sheet flow: fields render as stream events arrive, then the final validated result replaces the partial view; loading, error with *Retry*, `cached` badge for debugging, *Regenerate*, and prefilled save. Long-press sentence selection and the *Sentence* button.

**Database.** Migration: `generated_explanations` with the `(UserId, CacheKey, CreatedAt desc)` index and cascade from sentences.

**Tests.**
- Unit: cache key stability and sensitivity to each input including sentence id; context capping order; output validation (missing required field → invalid attempt); partial-JSON field extraction used by the stream (fields are emitted only when complete).
- Integration with the fake: first call `cached: false`, second `cached: true`, fake invoked once; the stream endpoint emits `field` events then `done`, and a cached hit emits only `done`; the same selection on an identical sentence in a second document calls the fake again; deleting the document removes its explanations; `regenerate` stores a second row; sentence kind requires the full sentence text; provider failure → 503 (or an `error` event on the stream) and no row.
- Provider adapter: request construction (schema, explanation language, context) and response parsing against a stubbed `IChatClient` and recorded fixtures; error mapping for 429/5xx/timeout; exactly two attempts on a transient failure and on invalid JSON, one attempt on a non-transient failure; a retried stream emits `reset` before the second attempt.

**Acceptance criteria.** S12 in full; S9 sentence selection; S15 `features.explanations`. Works end to end against a real model through the same adapter (verified with an OpenAI-compatible server; D18 removed the local-model option afterwards).

**Status.** Implemented on branch `slice-8-explanations` (stacked on Slice 7). Notes:
- `IExplanationProvider` has one method, `StreamAsync` (chunks, `Reset`, `Completed`); `ExplanationService` turns the stream into `field`/`reset`/`done`/`error` events, extracting fields from partial JSON with `Utf8JsonReader` in non-final mode, and the non-streaming endpoint reads the same events. SSE uses .NET 10 `TypedResults.ServerSentEvents`; the client reads it through `HttpClient` download progress so the 401 interceptor still applies.
- `ChatClientExplanationProvider` (Providers) implements the two-attempt policy around the whole streamed operation with a per-attempt timeout; `OpenAIChatClientFactory` builds the OpenAI `IChatClient` (optionally for another OpenAI-compatible `BaseUrl`), with the SDK's own retries off. Packages: `Microsoft.Extensions.AI.OpenAI` 11.0.1 (not the 11.1.0 published two days before the slice). An `ollama` compose profile was added and then removed again in the same slice (D18).
- **Ollama removed (D18, at the author's request):** only paid models will be used, so the `Ollama` type, the compose profile, and their docs and test are gone; `Fake` stays for development and tests.
- Long-press sentence selection is not implemented; the *Sentence* button is (MVP_SPEC S9 explains why).
- **OpenAI model not chosen yet**: no API key was available while building the slice. The model is plain configuration; choose it when a key exists, and let the Slice 9 evaluation report confirm the choice.
- Real-model check: the Ollama image needs about 8 GB, too much for the shared verification machine (95 % disk), so a llama.cpp server, which offers the same OpenAI-compatible API with `json_schema` output, ran Qwen2.5-3B-Instruct (Q4_K_M) as `Type=Ollama` behind the production compose stack. Streaming worked end to end (first field after about 4 s, complete after 13–18 s on 8 CPU cores, cached repeat in 37 ms, save prefilled from the explanation). Quality of the 3B model was poor (whole-sentence translations, the German paraphrase written in Russian, an inflected headword); a prompt clarification (explain only the selection, the language of each field) improved focus. This is the motivating example for the Slice 9 evaluation set. The model and images were removed afterwards.
- Tests: Core 206 (context capping, cache key stability and sensitivity, output validation, partial-field extraction), Api 148 (adapter: chunks/usage/model, request contents, retries on invalid output and on 408/429/503, no retry on 400/401/404, per-attempt timeout, caller cancellation; the real OpenAI client against a stub handler with a recorded stream: request body with `json_schema`, usage from the final chunk, exactly two requests after a 429, a configured base URL; endpoints with the fake: cache hit, explanation language and metadata, other document, regenerate, sentence kind, deletion cascade, validation codes, provider failure 503 with nothing stored, stream order, cached stream, error stream, features), web 98 (SSE parser, sheet streaming/reset/done/error/retry/regenerate/prefill/sentence/feature off).
- New error codes: `invalid_kind`, `invalid_selection`, `selection_not_in_sentence`, `sentence_text_mismatch`, `explanation_unavailable`.

**Depends on.** Slice 7.

---

## Slice 9 ◐ AI quality and cost: evaluations and LLM telemetry

**User-visible outcome.** The author can see what the AI costs and how often the cache saves a call (an *AI usage* section on the settings page), and the repository contains a reproducible evaluation report showing how well explanations work for German and English, per model. **This is the first portfolio checkpoint** (see "Portfolio readiness").

**Backend.**
- Cost: `Providers:Pricing` configuration (per model, input and output price per million tokens); `GeneratedExplanation` stores `EstimatedCostUsd` computed at write time from that table (null when the model has no price). `GET /api/me/ai-usage?month=YYYY-MM` returns calls, cache hits, input/output tokens, estimated cost, p50/p95 latency, grouped by feature and model.
- Telemetry (D16): OpenTelemetry tracing and metrics for provider calls using the GenAI semantic conventions (operation, model, token usage, latency, cache hit), exported over OTLP only when an endpoint is configured. `compose.yaml` gains an optional `observability` profile with a standalone trace viewer for local inspection. Logging stays as it is.
- Evaluations (D17): new console project `evals/AdaptiveReader.Evals` referencing `Core` and `Providers`.
  - Dataset `evals/datasets/explanations.jsonl`: 40–60 cases, `de` and `en`, words, separable verbs, idioms, and sentences, each with expected headword, part of speech, and key meaning terms; only synthetic or provenance-noted public-domain text (D13).
  - Deterministic checks: schema validity, headword match after normalisation, part-of-speech match, explanation written in the requested language, required fields present, latency and tokens recorded.
  - Model-graded check: a judge prompt (versioned like `ExplanationPrompts`) scores `meaningInContext` and `translation` against the expected meaning on a 1–5 rubric with a one-line reason.
  - Output: a Markdown report in `evals/reports/` (per model: pass rates per check, mean judge score, cost, p50/p95 latency, worst cases). Reports are committed; README links the latest one.
  - The run is reproducible: dataset, prompt version, judge prompt version, model, and date are in the report header.

**Frontend.** *AI usage* section on the settings page (month selector, the numbers above as a small table).

**Database.** Migration: `EstimatedCostUsd` on `generated_explanations`.

**CI.** The normal workflow builds the evals project and runs it against the fake provider (proves the harness; no network, no key). A separate `workflow_dispatch` workflow runs it against a real model with a repository secret and uploads the report as an artifact; nothing calls a real model on push.

**Tests.**
- Unit: cost calculation and missing-price handling; each deterministic check on hand-written passing and failing outputs; report rendering from a fixed result set.
- Integration: `ai-usage` aggregates seeded explanation rows correctly and only for the current user; cache hits are counted from requests, not rows.

**Status (2026-12-10).** Everything is implemented and verified except the real-model report, which waits for the author's API key (D18); the slice stays ◐ until that report is committed. Notes:
- Cost: `PricingOptions` (USD per million tokens, dated snapshot ids match their alias by prefix) with an empty price table in `appsettings.json`: prices are copied from the vendor when the model is chosen, never assumed. `GeneratedExplanation.EstimatedCostUsd`; cache hits are recorded per request in `ai_cache_hits`, because a stored row can be served many times. Migration `AddAiUsage`.
- `GET /api/me/ai-usage` and the *AI usage* section on the settings page (month picker, per-model calls, cache hits, tokens, p50/p95 latency, cost or "no price", incomplete-total hint).
- Telemetry (D16): `UseOpenTelemetry` around the chat client (GenAI spans without prompt text), an `explanation` span and `adaptive_reader.*` metrics from Core, ASP.NET Core and HttpClient instrumentation limited to `/api`, OTLP export only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; compose `observability` profile with Aspire Dashboard 13.6.2. Verified on the compose stack: traces and metrics arrived in the dashboard, and the settings page showed 1 call, 2 cache hits, and the estimated cost after three requests.
- Evaluations (D17): `evals/AdaptiveReader.Evals` with 44 synthetic cases (26 de, 18 en), five deterministic checks, a `judge-v1` rubric, and a Markdown report; `tests/AdaptiveReader.Evals.Tests`. CI runs the harness tests and a full run against the fake; `evals.yml` is the manual real-model workflow with the `OPENAI_API_KEY` secret. A test caught a headword-normalisation bug (article removed before the placeholder) before any real run.
- Tests: Core 219, Api 156, Evals 16, web 102.
- Provider change (D19, 2026-12-16): `Type = OpenRouter` with routing preferences (`require_parameters`, `data_collection: deny`, optional `zdr`) added by a request policy in the OpenAI SDK pipeline, and the per-call cost OpenRouter reports read from the SDK's raw usage object (verified with a probe that the SDK keeps the unmodelled `cost` field) and stored instead of an estimate. Evaluations run with `--provider openrouter` and `OPENROUTER_API_KEY`; `evals.yml` uses the secret of that name. Tests: Api 164.
- Open: the real-model report and the choice of model need the OpenRouter key; the README's short checkpoint version (*AI engineering at a glance*) is in place.

**Acceptance criteria.** S16 for explanations. One committed report for the configured paid model (with the author's API key), with a short reading of the results in `evals/README.md`; a second paid model may be compared in the same format (D15). `dotnet test` and CI never call a real provider.

**Depends on.** Slice 8.

---

## Slice 10 ☑ Vocabulary page with encounters

**User-visible outcome.** A *Vocabulary* page lists saved items with filters and search; an item page shows every encounter with its sentence and document and jumps back into the reader; status, headword, notes, and encounters can be edited or deleted.

**Backend.** `GET /api/vocabulary` (paging, filters, search), `GET /api/vocabulary/{id}`, `PATCH /api/vocabulary/{id}` (status, headword with 409 on collision), `PATCH …/encounters/{id}`, `DELETE …/encounters/{id}`, `DELETE /api/vocabulary/{id}`.

**Frontend.** List with language/status filters and search box; detail page; inline edits; navigation to `/read/:documentId/:sectionId#sentence` scrolling to the sentence.

**Database.** None.

**Tests.** Integration for every endpoint including paging bounds, search matching on the normalised headword, 409 on headword collision, deleting the last encounter keeps the item.

**Acceptance criteria.** S11 in full; W5 workflow end to end.

**Status.** Implemented on branch `slice-10-vocabulary-page` (stacked on Slice 9). Notes:
- `VocabularyService.UpdateAsync` owns the headword rules (409 with the other item's id, casing-only changes allowed, a concurrent conflict mapped to the same 409); reads and the encounter edits are plain EF queries in the endpoints, each scoped through the owning user's item. Deleting the last encounter keeps the item.
- The list page loads 50 items at a time with *Load more*; language and status filters are toggles; search is debounced (300 ms) and only the newest request may update the list. The item page edits headword, status, and notes in place and confirms deletions.
- The reader honours `#<sentenceId>`: it scrolls there, highlights it, and reports it as the position. In the action sheet, *Saved* now opens the vocabulary item (MVP_SPEC S9).
- Manual check (production compose stack, Playwright as a Pixel 7, *Die Verwandlung*): three saves from the reader → list newest first; search `GESCH` → `geschehen`; status Known and a Russian note; renaming `erwachen` to `Geschehen` → the collision message with a link; *Open in reader* after scrolling away → the reader centred and highlighted the saved sentence and the URL kept the fragment; *Saved* → the item; the Known filter → `erwachen`.
- Tests: Api 191 (list order and latest encounter, filters, normalised search, paging and its bounds, detail with reader references, ownership 404s, status and headword changes, collision 409 across and within languages, invalid changes, notes, encounter of another item, last-encounter deletion, item deletion), web 117 (list filters, debounce, load more, stale response, empty state; item page collision, status, note, deletions; reader fragment jump; *Saved* opens the item).
- New error codes: `invalid_paging`, `invalid_status`, `vocabulary_item_not_found`, `encounter_not_found`, `headword_taken`.

**Depends on.** Slice 9 in the order of work; functionally it needs only Slice 7. Moved after the AI slices: the explanation flow is more valuable for daily reading and for the portfolio than browsing saved items, and saving already works from Slice 7.

---

## Slice 11 ◐ Pronunciation

**User-visible outcome.** *Listen* plays the selected word, phrase, or sentence at normal or slow speed. Repeated playback is instant.

**Backend.**
- `Speech` module: contracts from ARCHITECTURE §6.2, `AudioClip`, `SpeechService` with cache key and voice resolution, `FakeTextToSpeechProvider` (returns a tiny valid silent MP3).
- `POST /api/speech/clips`, `GET /api/speech/clips/{id}` with immutable cache headers; `features.speech`.
- Real provider in `Providers` behind `Providers:Speech:Type`, same resilience pattern. Vendor: Soniox (`POST /tts`, MP3) through an `HttpClient` adapter, after a short listening test of its German voices (D19, open decision #2).
- `ai-usage` (Slice 9) includes speech calls and characters synthesised.

**Frontend.** Listen button with loading state, `HTMLAudioElement` playback, speed toggle (1.0 / 0.7), hidden when `features.speech` is false.

**Database.** Migration: `audio_clips`.

**Tests.**
- Unit: cache key normalisation (whitespace variants → same key; casing variants → different keys).
- Integration with the fake: second request for the same text does not call the provider; text > 500 characters → 400; unsupported language → 400; clip endpoint returns the stored content type and cache headers.
- Provider adapter: request and error mapping with fixtures; at most two attempts on transient failure.

**Acceptance criteria.** S13 in full. **The MVP is functionally complete after this slice.**

**Status (2026-12-16).** Implemented and verified with the fake; the live Soniox check and the choice of German and English voices wait for the author's Soniox key (D19), so the slice stays ◐ until then. Notes:
- `SonioxSpeechProvider` was written from the REST reference (`POST /tts`, request fields, error statuses and `error_type`, `tts-rt-v2`) and tested against a stub handler; it has not called the real service yet. Voices are required configuration because the documentation lists no recommended German voices.
- Usage: clips record who caused them and their latency, cache hits go to `ai_cache_hits` (`speech`), and the usage page shows characters for speech with an unknown cost (Soniox bills audio tokens and does not report them per request). Migration `AddAudioClips`.
- The fake returns ten silent MPEG-1 Layer III frames; Chromium decoded them (0.26 s) and `play()` resolved at 1.0 and 0.7 on the compose stack, with one `POST` for two plays.
- Tests: Core 223 (key normalisation, the fake's frames), Api 219 (generate once, whitespace and casing, metadata, validation, 404/401, provider failure 503 with nothing stored, concurrent requests, usage row, features; Soniox request body, retries on 408/429/500/503, network error and timeout, single request on 400/401/402/403, two failures, 200 without MP3; startup validation), web 126 (player cache, speed, pitch, stop, errors, key normalisation; Listen visibility, loading, sentence text, error, stop on close; speech row in usage).
- New error codes: `invalid_text`, `speech_unavailable`, `clip_not_found`.
- To finish: set `Providers:Speech:Type=Soniox`, the key, and `Voices:de` / `Voices:en` after listening to a few voices on German and English sentences from the author's books.

**Depends on.** Slice 10.

---

## Slice 12 ◐ Polish, demo mode, and portfolio readiness

**User-visible outcome.** The app is pleasant enough to use every day, and the repository explains itself to a reviewer.

**Backend.** Logging review (provider calls carry correlation id, latency, tokens, cache hit); health endpoint reports migrations applied; small fixes found during real use.

**Demo mode.** `Demo:Enabled` configuration for a public instance: the seeded public-domain documents only, import and destructive endpoints return 403 `demo_read_only`, explanations and audio are served only from rows pre-generated by a `--demo-warmup` switch (a cache miss returns 503 `explanation_unavailable`, so a public visitor can never spend tokens), explanation language `en`, strict per-IP rate limiting, and a visible *Demo* banner. The author's own instance never runs in demo mode, and no user-imported text is ever served by it. New error code `demo_read_only`.

**Frontend.** Empty states, loading skeletons, keyboard support on desktop (arrow keys for sections), selected-sentence styling, confirmation on leaving an unsaved import, favicon and app name.

**Database.** Only if a real-use bug requires it.

**Infrastructure.** README rewritten for a two-minute reviewer: an animated GIF of select → streamed explanation → save → listen, an architecture diagram, an *AI engineering* section (provider boundary, structured output, streaming, caching, prompt versioning, cost tracking, evaluation report with model comparison), screenshots from the sample documents, CI badges; verify a fresh clone follows README to a running app with `docker compose` and no API key (fake provider).

**Tests.** Fill gaps found in a coverage review of the acceptance criteria; no new test tooling.

**Tests.** Integration: demo mode (S17) blocks every write endpoint with 403 and never calls a provider on a cache miss.

**Acceptance criteria.** Demo instance deployed from the same image with `Demo:Enabled=true`. Every story S1–S17 is demonstrable on the sample documents; README's run and deploy instructions verified from a clean checkout.

**Status (2026-12-23).** Implemented and verified locally; it stays ◐ until the demo is warmed up with real providers and deployed publicly, and the README gets the animated GIF of a real streamed explanation (both need the OpenRouter and Soniox keys). Notes:
- Demo mode as in MVP_SPEC S17 and D20: `Api/Demo` (options, read-only middleware, stored-only providers, `GET /api/demo`, `POST /api/auth/demo`, `DemoWarmup` with `samples/demo-warmup.json`: 9 selections and 2 sentences). Provider keys are optional in a demo; types and voices are not.
- Health reports `appliedMigrations` and answers 503 `migrations_pending` when the schema is behind. Logging was already complete (provider, model, latency, tokens, cost, cache hit, trace scope in JSON logs); nothing to add.
- Frontend: *Demo* banner with the repository link, *Open the demo* on the login page, demo hides *Add text*, rename/delete, and *Save to Learning*, sends no progress, explains a miss; ← / → change sections on desktop (not while typing or with a sheet open); leaving the import page with unsaved text or a chosen file asks first; app name, description, and an SVG icon replace the Angular defaults; loading skeletons in the library and the reader.
- README rewritten for a reviewer: pitch, three real screenshots from the sample texts, what it does, a Mermaid architecture diagram, *AI engineering at a glance*, engineering facts with test counts, status, public demo instructions, CI badge.
- Verification: a fresh `git clone` followed the README deploy steps (`.env` from `.env.example`, `docker compose --profile prod up -d --build`) to a healthy app in about 30 s with no API key; on that stack `--demo-warmup` with the fakes stored 11 items without failures, the same switch on a demo instance exited with code 2, and the demo served the samples, refused an import with 403, and allowed sign-in; Playwright as a Pixel 7 saw the banner, no *Add text*, the underlined planned words, a cached explanation and audio for `flickte`, no save for a new word, and the demo message for a miss, with only sign-in, explanation, and clip requests as writes.
- Tests: Api 227 (every write refused in the demo, demo sign-in only in the demo, stored answers served and misses 503 without provider calls including *Regenerate*, per-IP limit, warm-up resolves every planned sentence and stores vocabulary, explanations and audio, demo needs no keys but needs voices, health migrations), web 139 (demo service and banner, login demo button, library in the demo, no progress in the demo, arrow keys, unsaved-import guard, demo miss message, skeletons).
- New error codes: `demo_read_only`, `migrations_pending`.
- To finish: with the keys, run the warm-up for the real demo database, deploy with `DEMO_ENABLED=true`, record the GIF (select → streamed explanation → save → listen) for the README, and put the demo URL in the README.

**Depends on.** Slice 11.

---

## Portfolio readiness

- **After Slice 5** the project is a credible, deployed full-stack application with tests, CI, Docker, and real daily use, but it is only a reader.
- **After Slice 9 (checkpoint)** it demonstrates the core engineering argument and the AI-engineering skills a reviewer looks for: deterministic state separated from stored, versioned AI output behind a provider boundary; structured output with validation and bounded retries; streaming to the UI; caching; token and cost accounting; OpenTelemetry for provider calls; a fake for tests and development without a key; a committed evaluation report comparing models. The README is updated at this point already (short version of the Slice 12 README).
- **After Slice 12** it is complete as a Senior .NET full-stack + AI-integration portfolio project (Roadmap Checkpoint A), with a public read-only demo.
- Everything after Slice 12 lives in [ROADMAP.md](ROADMAP.md) as *candidates* and passes the usefulness filter described there before it becomes a slice.

## Open Decisions Before Coding

Only decisions that materially affect implementation are listed. Each has a default; coding can begin with the defaults unless stated otherwise.

| # | Decision | Why it matters | Recommended default | Safe to start coding? |
|---|---|---|---|---|
| 1 | Which LLM vendor and model for explanations | Determines the chat backend behind the adapter and the account to create | **Decided (D15, D18, D19):** `Microsoft.Extensions.AI` `IChatClient` in the adapter; paid models through OpenRouter (OpenAI directly remains possible); `Fake` without a key. The concrete model is chosen from the first evaluation report, which compares two or three candidates on the same dataset. | Choose when the OpenRouter key is available. |
| 2 | Which TTS vendor | Determines the second adapter, voice quality for German, and cost | **Decided (D19):** Soniox, subject to a listening test of its German voices at the start of Slice 11. | Yes. Needed only in the second half of Slice 11. |
| 3 | Explanation language default | Prefills prompts and the settings page | `en`, changeable in settings. If the author prefers explanations in their native language, set it there; no code change. | Yes. |
| 4 | Deployment target | Affects the reverse-proxy note and backup instructions in Slice 5, nothing in code | A small VPS running Docker Compose with Caddy in front. | Yes. Slice 5 documents whatever target is chosen. |
| 5 | Exact framework versions | Pins the templates used in Slice 1 | The current .NET LTS and the current stable Angular major at the time Slice 1 starts; record the versions in README. | Yes. |
| 6 | Whether to accept a `.txt` file in the import form in addition to paste | Tiny frontend addition; no backend change | Paste only in Slice 3. **Superseded in part:** EPUB upload arrives in Slice 6 because reading real books is the primary use; `.txt` upload is still not planned. | Yes. |

No decision blocks Slice 1. **The repository is ready for implementation to begin with Slice 1.**
