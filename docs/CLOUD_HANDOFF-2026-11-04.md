# Adaptive Reader: Cloud-to-Local Handoff (2026-11-04)

**Canonical checkpoint for finishing the two parallel Claude Cloud sessions.** Read this before continuing locally. Do not repeat the completed architecture audit.

## Product and current boundary

Adaptive Reader is a personal German/English language-learning reader designed for real daily use. The current implementation covers reading, text import, and persisted reading position. Later slices add authentication, vocabulary encounters, context-aware AI explanations and speech. The reader is not yet safe to expose to the internet: **there is no authentication** and the API deliberately refuses to start outside `Development` / `Testing`.

The source-of-truth specs remain [MVP_SPEC](MVP_SPEC.md), [ARCHITECTURE](ARCHITECTURE.md), [IMPLEMENTATION_PLAN](IMPLEMENTATION_PLAN.md) and [DECISIONS](DECISIONS.md).

## GitHub checkpoint (verified 2026-11-04)

All five PRs are open **Drafts**, unmerged, with successful CI at the recorded heads. Re-fetch current heads before any merge.

| PR | Purpose | Head branch / verified commit | Base |
|---|---|---|---|
| [#1](https://github.com/DmytroKuzmenko/adaptive-reader/pull/1) | S1 .NET 10 backend, PostgreSQL, API, seeding, fail-closed guard | `feat/mvp-slice-1-backend` / `2f50149` | `main` |
| [#2](https://github.com/DmytroKuzmenko/adaptive-reader/pull/2) | S2 Angular 22 library, reader, sections, TOC, font sizing, OpenAPI types, frontend CI | `feat/mvp-slice-2-angular-reader` / `c5c8f7d` | S1 branch |
| [#3](https://github.com/DmytroKuzmenko/adaptive-reader/pull/3) | **Alternative S3 backend, created in parallel**; more import/validation/race tests | `feat/mvp-slice-3-document-api` / `81ea7ea` | S1 branch |
| [#4](https://github.com/DmytroKuzmenko/adaptive-reader/pull/4) | **Selected mainline S3**: backend import/rename/delete plus Angular UI | `feat/mvp-slice-3-import` / `3683b39` | S2 branch |
| [#5](https://github.com/DmytroKuzmenko/adaptive-reader/pull/5) | S4 reading-progress API, migration, observer/throttle, restore, Continue | `feat/mvp-slice-4-progress` / `e243e99` **before this docs update** | S3 #4 branch |

Graph:

```text
main
  └─ #1 S1 backend
       ├─ #3 S3 backend ALTERNATIVE (do not merge blindly)
       └─ #2 S2 Angular
            └─ #4 S3 integrated backend + web (chosen line)
                 └─ #5 S4 progress + this handoff
```

**Working development baseline:** `feat/mvp-slice-4-progress` (PR #5), which includes #1 + #2 + #4 + #5. It **does not** include the sibling #3. Preserve #3 until its distinct checks are ported or explicitly rejected.

## Confirmed validation

| PR | Evidence |
|---|---|
| #1 | Release build clean; Core 130/130, API 27/27 in GitHub CI |
| #2 | Backend/frontend CI green; Core 130/130, API 28/28, 18 frontend tests reported |
| #3 | Build 0 warnings/errors; Core 130/130, API 59/59 (27 old + 32 new) |
| #4 | Backend/frontend CI green at `3683b39`; 27 frontend tests reported locally |
| #5 | Backend/frontend CI green at `e243e99`; 44 frontend tests reported locally |

These are **historical results at recorded commits**, not a claim that the current docs-only head has already passed CI. No local developer smoke test or real-device UI check has been performed. Build/test results do not establish browser behavior or migration validity.

## Two S3 implementations: mandatory reconciliation before deleting #3

**PR #3 and #4 have materially different API contracts and test coverage.** They are not interchangeable commits.

| Concern | PR #3 alternative | PR #4 / chosen branch |
|---|---|---|
| Duplicate error code | `document_duplicate` | `duplicate_document` |
| Conflict response id property | `existingDocumentId` | `documentId` |
| Bad input | `validation_failed` with per-field `errors` | Specific stable codes such as `empty_text`, `invalid_language` |
| Tests | 32 new API tests, isolated per-test user | Angular import/rename/delete UI and own API tests |
| Additional evidence in #3 | Eight simultaneous identical imports, malformed payloads, rename-after-duplicate, reimport after deletion, boundary title lengths, per-user isolation | Matching UI, frontend OpenAPI/client integration, progress features from #5 |

**Recommendation:** keep **PR #4's API contract**, because its frontend and generated OpenAPI already depend on it. Review and port the *missing scenarios* from #3 into the mainline test suite, adapting expected codes and response fields to #4's contract. Do **not** cherry-pick the entire #3 commit, replace `DocumentEndpoints.cs`, or merge two divergent S3 branches.

Only after the useful tests and any findings are integrated, retested, and documented should PR #3 be closed as **superseded** and its branch deleted. Until then, **do not delete the branch**: it contains unique tests.

## Readiness gates before merges and branch cleanup

1. **Local smoke:** from PR #5 branch on a normal developer machine with .NET 10, Node 22, npm, Docker and a browser, run `docker compose up -d`, `dotnet run --project src/AdaptiveReader.Api`, `cd web && npm ci && npm start`. Check a fresh DB, imported documents, reading, rename/delete, progress and persistence.
2. **Browser behavior:** 360px viewport with no horizontal scrolling; actual navigation/TOC; scroll and position restoration on reload, tab background, tab closure and section navigation; repeat on a physical phone if available.
3. **Migrations:** review hand-written initial migration and `20261105000000_AddReadingProgress.cs` (no Designer file) against the EF Core 10 model. Run `dotnet ef migrations list`, check for pending model changes, and apply on **disposable local PostgreSQL**. Validate clean create and upgrade from Slice 1 schema, and progress cascade. No production DB.
4. **Conflict:** compare #3 and #4 with a test matrix; port missing #3 tests, especially concurrent import 8x, malformed JSON, duplicate-after-rename and re-import-after-delete. Keep #4's public API error contracts and regenerate the OpenAPI snapshot/types if they change.
5. **Security:** confirm the fail-closed `SeededCurrentUser` startup guard stays enabled until Slice 5 authentication. Never deploy current development/Testing configuration to a publicly reachable host.
6. **Only after those pass:** merge #1 → #2 → #4 → #5 in order, validating GitHub CI and re-targeting the next stacked PR to `main` after its parent is merged. This repository's current workflow runs CI only, but inspect workflows again before any merge. Keep a reversible backup of branch SHAs and don't auto-delete branches needed as bases by open PRs.
7. **Branch cleanup last:** delete merged branches after no open PR depends on them. Close #3 as superseded **only after** reconciliation and then delete its branch. Do not force-push/rebase the stack merely for tidiness.

**No one should merge #3 as if it were the continuation of #2.**

## Next implementation: S5 authentication

After local verification and integration, implement S5 from [IMPLEMENTATION_PLAN](IMPLEMENTATION_PLAN.md), with local tools and one focused Draft PR: cookie login/logout, correct current-user principal, 401 flow, rate-limited login, user settings and production packaging. Retain the startup guard until proper auth replaces the seeded identity, and test unauthenticated access on every endpoint before enabling production mode.

Then S6 vocabulary capture → S7 vocabulary library → S8 contextual AI explanations → S9 TTS. Avoid inventing a new generalized platform or repeating the architecture study.

## Suggested next local Claude Code session

**Session:** new local session with the existing repository, not the old Cloud session. **Model:** Sonnet. **Thinking:** High. First prompt:

```text
Use docs/CLOUD_HANDOFF-2026-11-04.md, IMPLEMENTATION_PLAN.md,
MVP_SPEC.md, ARCHITECTURE.md and the five PRs as source of truth.
Do NOT begin Slice 5 yet.

Fetch all branches. Use feat/mvp-slice-4-progress as the selected
development line. Run .NET/backend, Angular and PostgreSQL local tests,
validate both EF migrations including clean-create and upgrade, and
perform the documented browser smoke test where tooling permits.

Compare PR #3 and PR #4 as alternative Slice 3 implementations.
Preserve the PR #4 API contract (as consumed by Angular and OpenAPI).
Port missing useful PR #3 tests/edge cases into a focused new Draft PR
based on the current #5 branch; fix any defects those tests reveal.
Never blindly merge/cherry-pick PR #3. Update the checklist in this
handoff with evidence, but never claim manual tests you did not run.

Do not merge, deploy, delete branches, modify production or remove
the SeededCurrentUser startup guard. Return a branch cleanup plan
after CI is green and the duplicate work has been reconciled.
```

## Cloud sessions

Both Claude Cloud sessions have produced their work in GitHub. They can be ended. No extra autonomous PR watching, tool retries or implementation is needed in those chats. Ending a Cloud chat is **not** merging PRs, deleting branches or deploying.
