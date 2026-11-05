# Implementation Plan

Vertical slices for building the MVP in [MVP_SPEC.md](MVP_SPEC.md) on the architecture in [ARCHITECTURE.md](ARCHITECTURE.md).
Each slice ends with a runnable repository and a user-visible result. A Claude Code session should implement **one slice at a time**, in order, and stop.

Status legend: ☐ not started · ◐ implemented or in progress, pending verification · ☑ done. Update the checkbox when a slice is merged.

> **Status (2026-11-04):** Slices 1–4 are merged into `main` (merge commit `80440356e1a9b29490e09d7887cd42da354df515` of PR #5; CI green on `main`) after local verification of the migrations and a 360px browser run. The alternative Slice 3 backend (PR #3) is closed as superseded. Slice 5 (login and container) is implemented and pending local verification ([SLICE5_VERIFICATION.md](SLICE5_VERIFICATION.md)). See [CLOUD_HANDOFF-2026-11-04.md](CLOUD_HANDOFF-2026-11-04.md) for the evidence, the remaining branch cleanup, and the open items.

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

## Slice 5 ◐ Login and a deployable container

**User-visible outcome.** The app asks for a password. It can be deployed with `docker compose` to a VPS and used on a phone as a plain reader with progress. This is the first slice the author can use daily.

**Backend.**
- Cookie authentication, `POST /api/auth/login`, `POST /api/auth/logout`, rate limiting on login, `ICurrentUser` backed by the cookie principal (replaces `SeededCurrentUser` outside tests), `GET /api/me` (`features` are both `false` until the providers exist), `PUT /api/me/settings`.
- Options validation: password required outside Development.
- `--migrate` command-line switch; forwarded-headers support; SPA static file hosting.

**Frontend.** Login page, auth guard, 401 interceptor → login, logout action, settings page for explanation language.

**Database.** No new tables (`User.ExplanationLanguage` exists from Slice 1).

**Infrastructure.** Multi-stage `Dockerfile`; `compose.yaml` gains an `app` service under a `prod` profile; `.env.example`; README deployment section (compose, migrate, reverse proxy note, backup note).

**Tests.**
- Integration: 401 without cookie; login success and failure; rate limit returns 429 after 5 attempts; authenticated flow through the existing endpoints; settings update.

**Acceptance criteria.** S14 in full, S15 (`features` both `false` until Slices 8 and 9). `docker compose --profile prod up` serves the SPA and API on one port.

**Status.** Implemented, **pending local verification** (not done until the checklist passes). Delivered: cookie auth with a session stamp, deny-by-default authorization, login limiter, forwarded headers from trusted proxies, `--migrate`, SPA hosting, `/api/me` and settings, Angular login/guard/401 handling/settings/sign-out, `Dockerfile`, compose `app` service, `.env.example`, `scripts/smoke-container.sh` and a CI job for it, [DEPLOYMENT.md](DEPLOYMENT.md). Decisions: D15–D17. Deviations and assumptions: `GET /api/me` already carries `features` (both `false`) because S15 and the task name it; the limiter counts all login attempts (D15); a cookie is bound to the current password (D15); the development password has a committed local default. Verified in the cloud session: .NET and Angular test suites against PostgreSQL 16, and a scripted 360 px Chromium run against the published app. **Not verified:** Docker image build, compose `prod` profile, `scripts/smoke-container.sh` outside CI, physical phone, Safari/Firefox, a real HTTPS proxy. Checklist: [SLICE5_VERIFICATION.md](SLICE5_VERIFICATION.md).

**Depends on.** Slice 4.

---

## Slice 6 ☐ Select a word or phrase and save it to Learning

**User-visible outcome.** Tap a word or select a phrase in a sentence, an action sheet appears, *Save to Learning* stores the item with its sentence, the saved surface form is marked in the text, and the button shows *Saved* afterwards.

**Backend.**
- `Vocabulary` module: `VocabularyItem`, `WordEncounter`, `VocabularyStatus`, `HeadwordNormalizer`, `VocabularyService` (upsert item, create/update encounter with snapshots).
- `POST /api/vocabulary`; section endpoint returns `encounters` for the section.

**Frontend.** Tokeniser, tap and native-selection handling with clamping to one sentence, action sheet (bottom sheet on mobile), save dialog with editable headword and note, encounter marks in the reader.

**Database.** Migration 3: `vocabulary_items`, `word_encounters` with unique and partial indexes; set-null foreign keys to sentences and documents.

**Tests.**
- Unit: headword normalisation; tokeniser (frontend); selection clamping (frontend).
- Integration: save creates item and encounter; second save of the same headword from another sentence reuses the item; same sentence twice does not duplicate; surface form not in sentence → 400; language mismatch → 400; deleting the document nulls `sentenceId` and keeps snapshots; section payload includes encounters.

**Acceptance criteria.** S9 (word and phrase; sentence selection arrives in Slice 8), S10, and the reader-marking rule of S11.

**Depends on.** Slice 5.

---

## Slice 7 ☐ Vocabulary page with encounters

**User-visible outcome.** A *Vocabulary* page lists saved items with filters and search; an item page shows every encounter with its sentence and document and jumps back into the reader; status, headword, notes, and encounters can be edited or deleted.

**Backend.** `GET /api/vocabulary` (paging, filters, search), `GET /api/vocabulary/{id}`, `PATCH /api/vocabulary/{id}` (status, headword with 409 on collision), `PATCH …/encounters/{id}`, `DELETE …/encounters/{id}`, `DELETE /api/vocabulary/{id}`.

**Frontend.** List with language/status filters and search box; detail page; inline edits; navigation to `/read/:documentId/:sectionId#sentence` scrolling to the sentence.

**Database.** None.

**Tests.** Integration for every endpoint including paging bounds, search matching on the normalised headword, 409 on headword collision, deleting the last encounter keeps the item.

**Acceptance criteria.** S11 in full; W5 workflow end to end.

**Depends on.** Slice 6.

---

## Slice 8 ☐ Contextual explanation (fake provider, then the real one)

**User-visible outcome.** *Explain* on a word, phrase, or sentence shows a structured explanation in the reader. The same selection in the same sentence is instant the second time. *Save to Learning* from the explanation prefills headword and note. Sentence selection (long press) is added.

**Backend.**
- `Explanations` module: contracts from ARCHITECTURE §6.1, `ExplanationPrompts` v1, `ExplanationCacheKey`, `GeneratedExplanation`, `ExplanationService` (context building with the 2,000-character cap, lookup, validation, storage, `regenerate`), `FakeExplanationProvider`.
- `POST /api/explanations`; `GET /api/me` `features.explanations` is computed from `Providers:Explanation:Type` (it is `false` since Slice 5).
- Step 2 of the slice: the real provider in `Providers` owning the resilience policy around the whole operation (max two attempts, 30 s per attempt, retry only on transient HTTP/network failure or invalid structured output; no separate `HttpClient` retry handler), structured JSON output parsing, token usage and model captured from the response, options validated on startup. Behind `Providers:Explanation:Type`.

**Frontend.** Explanation panel in the action sheet flow with loading, error with *Retry*, `cached` badge for debugging, *Regenerate*, and prefilled save. Long-press sentence selection and the *Sentence* button.

**Database.** Migration 4: `generated_explanations` with the `(UserId, CacheKey, CreatedAt desc)` index and cascade from sentences.

**Tests.**
- Unit: cache key stability and sensitivity to each input including sentence id; context capping order; output validation (missing required field → invalid attempt).
- Integration with the fake: first call `cached: false`, second `cached: true`, fake invoked once; the same selection on an identical sentence in a second document calls the fake again; deleting the document removes its explanations; `regenerate` stores a second row; sentence kind requires the full sentence text; provider failure → 503 and no row.
- Provider adapter: request body construction and response parsing from recorded fixtures; error mapping for 429/5xx/timeout; exactly two attempts on a transient failure and on invalid JSON, one attempt on a non-transient failure.

**Acceptance criteria.** S12 in full; S9 sentence selection; S15 `features.explanations`.

**Depends on.** Slice 7.

---

## Slice 9 ☐ Pronunciation

**User-visible outcome.** *Listen* plays the selected word, phrase, or sentence at normal or slow speed. Repeated playback is instant.

**Backend.**
- `Speech` module: contracts from ARCHITECTURE §6.2, `AudioClip`, `SpeechService` with cache key and voice resolution, `FakeTextToSpeechProvider` (returns a tiny valid silent MP3).
- `POST /api/speech/clips`, `GET /api/speech/clips/{id}` with immutable cache headers; `features.speech`.
- Real provider in `Providers` behind `Providers:Speech:Type`, same resilience pattern.

**Frontend.** Listen button with loading state, `HTMLAudioElement` playback, speed toggle (1.0 / 0.7), hidden when `features.speech` is false.

**Database.** Migration 5: `audio_clips`.

**Tests.**
- Unit: cache key normalisation (whitespace variants → same key; casing variants → different keys).
- Integration with the fake: second request for the same text does not call the provider; text > 500 characters → 400; unsupported language → 400; clip endpoint returns the stored content type and cache headers.
- Provider adapter: request and error mapping with fixtures; at most two attempts on transient failure.

**Acceptance criteria.** S13 in full. **The MVP is functionally complete after this slice.**

**Depends on.** Slice 8.

---

## Slice 10 ☐ Polish for daily use and portfolio readiness

**User-visible outcome.** The app is pleasant enough to use every day, and the repository explains itself to a reviewer.

**Backend.** Logging review (provider calls carry correlation id, latency, tokens, cache hit); health endpoint reports migrations applied; small fixes found during real use.

**Frontend.** Empty states, loading skeletons, keyboard support on desktop (arrow keys for sections), selected-sentence styling, confirmation on leaving an unsaved import, favicon and app name.

**Database.** Only if a real-use bug requires it.

**Infrastructure.** README with screenshots (from the sample documents), a short "How it works" section linking to the docs, badges for CI; verify a fresh clone follows README to a running app.

**Tests.** Fill gaps found in a coverage review of the acceptance criteria; no new test tooling.

**Acceptance criteria.** Every story S1–S15 is demonstrable on the sample documents; README's run and deploy instructions verified from a clean checkout.

**Depends on.** Slice 9.

---

## Portfolio readiness

- **After Slice 5** the project is a credible, deployed full-stack application with tests, CI, Docker, and real daily use, but it is only a reader.
- **After Slice 8** it demonstrates the project's core engineering argument: deterministic state separated from stored, versioned AI output behind a provider boundary, with a fake for development and tests.
- **After Slice 10** it is ready to show as a Senior .NET full-stack portfolio project (Roadmap Checkpoint A). Everything beyond that (adaptation, review loop) adds product depth, not credibility.

## Open Decisions Before Coding

Only decisions that materially affect implementation are listed. Each has a default; coding can begin with the defaults unless stated otherwise.

| # | Decision | Why it matters | Recommended default | Safe to start coding? |
|---|---|---|---|---|
| 1 | Which LLM vendor and model for explanations | Determines the single real adapter in `Providers`, the account to create, and whether a local model can be used without a key | Choose one vendor with an official .NET client and JSON-structured output, using its smallest current model that handles German well. Either Anthropic Claude (Haiku 4.5 class) or an OpenAI-compatible endpoint is a sound choice; the OpenAI-compatible route additionally allows a local Ollama model for key-less development. | Yes. Slices 1–7 never touch the provider; Slice 8 starts with the fake. Decide before the second half of Slice 8. |
| 2 | Which TTS vendor | Determines the second adapter, voice quality for German, and cost | A neural TTS service with a free or cheap tier and good German voices (Azure Speech is the usual candidate; OpenAI TTS keeps one vendor if #1 is OpenAI). | Yes. Needed only in the second half of Slice 9. |
| 3 | Explanation language default | Prefills prompts and the settings page | `en`, changeable in settings. If the author prefers explanations in their native language, set it there; no code change. | Yes. |
| 4 | Deployment target | Affects the reverse-proxy note and backup instructions in Slice 5, nothing in code | A small VPS running Docker Compose with Caddy in front. | Yes. Slice 5 documents whatever target is chosen. |
| 5 | Exact framework versions | Pins the templates used in Slice 1 | The current .NET LTS and the current stable Angular major at the time Slice 1 starts; record the versions in README. | Yes. |
| 6 | Whether to accept a `.txt` file in the import form in addition to paste | Tiny frontend addition; no backend change | Paste only in Slice 3; add file upload later if pasting on a phone proves annoying. | Yes. |

No decision blocks Slice 1. **The repository is ready for implementation to begin with Slice 1.**
