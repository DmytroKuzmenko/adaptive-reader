# Adaptive Reader: Cloud-to-Local Handoff (2026-11-04)

> **Update (Slice 5):** the statements below that authentication is absent and that the host refuses to start outside Development/Testing describe the state before Slice 5. Slice 5 replaced `SeededCurrentUser` and that startup guard with cookie authentication and a fail-closed password requirement; see [SLICE5_VERIFICATION.md](SLICE5_VERIFICATION.md) and [DEPLOYMENT.md](DEPLOYMENT.md). The rest of this document is a historical record.

**Canonical checkpoint for finishing the two parallel Claude Cloud sessions.** Read this before continuing locally. Do not repeat the completed architecture audit.

> **Update (2026-11-04, consolidation session):** the readiness gates below were run on a real PostgreSQL, the real app and a real Chromium; results, two defects found and fixed, and the merge/cleanup sequence are in [Consolidation results](#consolidation-results-2026-11-04) at the end of the gates. Branch `claude/adaptive-reader-consolidate-slices-gp265f` = PR #5 + the fixes recorded there.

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

These are **historical results at recorded commits**, not a claim that the current docs-only head has already passed CI. As of the consolidation session, the local smoke test, the migrations and a 360px browser run have been performed (see below); a physical-device check has not.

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
6. **Only after those pass:** merge the stack (superseded by the single-merge sequence in "Merge and cleanup plan" below: retarget #2, #4 and #5 to `main`, merge #5 with a merge commit). This repository's current workflow runs CI only, but inspect workflows again before any merge. Keep a reversible backup of branch SHAs and don't auto-delete branches needed as bases by open PRs.
7. **Branch cleanup last:** delete merged branches after no open PR depends on them. Close #3 as superseded **only after** reconciliation and then delete its branch. Do not force-push/rebase the stack merely for tidiness.

**No one should merge #3 as if it were the continuation of #2.**

## Consolidation results (2026-11-04)

Run by a Claude Code cloud session on branch `claude/adaptive-reader-consolidate-slices-gp265f` (PR #5 head `d551bcc` plus the commits listed under "Changes made"). Environment: Ubuntu 24.04 container, .NET SDK 10.0.114 (Ubuntu package), Node 22.23, Chromium (Playwright) at 360×740 with touch emulation, `dotnet-ef` 10.0.14. Every result below was observed in this session.

### Gate checklist

| # | Gate | Result | Evidence |
|---|---|---|---|
| 1 | Local smoke: fresh DB, `dotnet run` (Development), `ng serve` | ✅ | Empty `adaptive_reader` database created, migrated and seeded by the app (2 documents); API on :5000, Angular dev server on :4200 proxying `/api` |
| 2 | Browser behaviour | ✅ 28/28 scripted checks, with two caveats below | See "Browser smoke" |
| 3 | Migrations on disposable PostgreSQL | ✅ | See "Migrations" |
| 4 | #3 vs #4 reconciliation | ✅ | See "PR #3 reconciliation" |
| 5 | Fail-closed guard intact | ✅ | `Program.cs` guard untouched; `ProductionStartupTests` pass; starting with no environment set (Production) exits with "Refusing to start in the 'Production' environment… SeededCurrentUser" |
| 6–7 | Merge, cleanup | ⏳ not done, awaiting authorization | See "Merge and cleanup plan" |

### Build and tests (at the final commit of this branch)

| Check | Result |
|---|---|
| `dotnet build AdaptiveReader.sln -c Release` | 0 warnings, 0 errors |
| `AdaptiveReader.Core.Tests` | 142/142 |
| `AdaptiveReader.Api.Tests` (Testcontainers `postgres:17-alpine`, as in CI) | 73/73 (62 before this session + 11 ported/new) |
| Angular `npm test` | 47/47 in 10 files (44 before + 3 new) |
| Angular `npm run build` | succeeds |
| `npm run api:types` | no diff, so `schema.d.ts` matches `web/openapi/v1.json` |

GitHub CI has **not** been run on these new commits; it only triggers on a pull request or a push to `main`.

### Migrations

Disposable PostgreSQL **16.15** (the project targets 17; the migrations use no version-specific features, and the Testcontainers suite ran against 17). Commands used `--project src/AdaptiveReader.Core --startup-project src/AdaptiveReader.Api --configuration Release --no-build`. Note `-c` means `--context` in `dotnet ef`; use `--configuration`.

- `dotnet ef migrations list` finds both: `20261104000000_InitialCreate`, `20261105000000_AddReadingProgress`. The hand-written `AddReadingProgress` has no Designer file but carries `[DbContext]`/`[Migration]` attributes, so it is discovered and applied.
- `dotnet ef migrations has-pending-model-changes`: "No changes have been made to the model since the last migration."
- **Empty database → latest:** both migrations apply cleanly.
- **Upgrade path:** database at `InitialCreate` with a user, document, section and two sentences inserted; migrating to latest applied only `AddReadingProgress`, data intact (1/1/2 rows).
- **Schema equality:** `pg_dump -s` of the empty-create database and the upgraded database is identical (apart from pg_dump's random `\restrict` token).
- **Cascades on `reading_progress`:** deleting the document removed the progress row; deleting the user removed documents, progress and sentences. PK `(UserId, DocumentId)` and four cascading foreign keys confirmed.
- **Down/Up:** reverting `AddReadingProgress` drops the table; re-applying restores it.

### Browser smoke (Chromium 360×740, touch, real API and database)

All 28 checks passed (`results.json` is not committed; the script lived in the session scratchpad):

- **No horizontal scroll** (`documentElement.scrollWidth <= innerWidth`) on: library, import page, duplicate state, reader, reader at the large font size, TOC drawer open, library with progress, delete dialog. Screenshots were inspected by eye for the library, reader, TOC, rename dialog and duplicate state.
- **Import:** empty form blocked client-side; a 60-paragraph synthetic text with two `#` headings imports and lands in the reader on section 1; re-importing the same text shows "Open existing document" (the one 409 console line).
- **Rename** (menu → dialog → Save) updates the title. **Delete:** Cancel keeps the document, confirm removes it (API then answers 404). **Re-import after delete** gives a new id.
- **Position:** opening a section saves immediately; scrolling is saved after the 2 s throttle; **reload restores the same sentence at the top**; Next saves the new section at once; the library shows the percentage and Continue and lists the most recently read document first; **Continue** reopens the saved section and sentence; `/read/:id` without a section lands on the saved section; TOC navigation saves.
- **Tab visibility:** a held (throttled) position was flushed to the server within 500 ms of `visibilitychange`; closing the tab (`pagehide`, keepalive PUT) saved a held position.

Not covered, and not claimed:

- The `visibilitychange` check **simulated** the hidden state (overrode `document.visibilityState` and dispatched the event); headless Chromium cannot truly background a tab. The close-tab check used a real page close.
- No physical phone and no Safari/Firefox. Touch was emulated, not real.
- Only the dev server was used; there is no production SPA hosting until Slice 5.
- Fonts (Roboto, Material Icons) loaded from Google Fonts in this run. `index.html` depends on that CDN; offline, icons render as text.

### Defects found and fixed

1. **Malformed or wrongly typed JSON bodies returned 500 in Development** (POST/PATCH/PUT). ASP.NET rethrows body-binding failures in Development unless `RouteHandlerOptions.ThrowOnBadRequest = false`. Integration tests missed it because they run in `Testing`. Fixed in `Program.cs`; the new test runs in both `Testing` and `Development` and fails without the fix. PR #3 had this fix; #4 did not.
2. **Rename dialog reloaded the page and never sent the PATCH in a real browser.** `<form (ngSubmit)>` without `[formGroup]` is not handled by `ReactiveFormsModule`, so the browser submitted the form natively. The component test mocked the dialog, so jsdom never saw it. Fixed with a `FormGroup`; `rename-dialog.spec.ts` fails against the old template.

### PR #3 reconciliation

#4's contract was kept unchanged (`duplicate_document`, `documentId`, specific codes; the OpenAPI snapshot and generated types did not change). `DocumentEndpoints.cs` was not replaced and no #3 commit was cherry-picked.

| PR #3 scenario | Status in the selected line |
|---|---|
| POST import and read back | Already covered (`Import_returns_201…`) |
| Trimmed provided title | Already covered |
| Title of exactly 200 characters (POST) | **Ported** (also PATCH) |
| Invalid language / text / title / headings-only / >1M | Already covered (different, more specific codes) |
| Rejected input creates nothing | **Ported** |
| Malformed bodies → 400 | **Ported**, extended to PATCH/PUT and to Development; **fixed a defect** |
| Duplicate → 409 with existing id, title and line endings ignored | Already covered for title and trailing newline; CRLF **ported** |
| Duplicate after rename | **Ported** |
| Other language / other user allowed | Already covered |
| 8 concurrent identical imports → one 201, seven 409 | **Ported** (passes; the unique-index race handling works) |
| PATCH summary, blank/over-long title, unknown id, other user unchanged | Already covered |
| DELETE cascade, unknown id, other user survives | Already covered |
| Re-import after delete | **Ported** |
| Repeat delete → 404 | **Ported** |
| Users only see their own imports | **Ported** |
| German sentence read-back (`Dr. Lehmann…`) | **Ported** |
| `validation_failed` with per-field `errors` map | **Deliberately not ported** (different public contract) |
| `HeaderCurrentUser` test helper | **Not needed** (#4 has `FixedUser`) |
| `docs/MVP_SPEC.md` S1/S5 edits | Not applied; #4's spec text already matches its contract |

Nothing unique to #3 remains worth keeping. PR #3 can be closed as superseded and its branch deleted (after the merge, see below).

### Remaining issues

- **Authentication is absent** (Slice 5). The guard stays; never deploy this configuration publicly.
- Real-device and Safari/Firefox checks are still outstanding (see caveats above).
- `index.html` loads Roboto and Material Icons from Google Fonts. Self-hosting is a later polish item, not needed now.
- `AddReadingProgress` has no Designer file; harmless (tests and `has-pending-model-changes` pass). Regenerating one would change history for no benefit.
- Warnings are not yet treated as errors (build has none).
- The CI workflow only runs on pull requests and pushes to `main`.
- Slice checkboxes in `IMPLEMENTATION_PLAN.md` stay ◐ until merge, per the plan's own rule. After the merge they can be ticked (S1–S4) in one small docs commit.

### Merge and cleanup plan (as planned before execution; the actual outcome is in "Merge and cleanup outcome" below)

Back up first; these are the heads at the time of writing:

```text
main                                   0273a67
feat/mvp-slice-1-backend               2f50149   (#1)
feat/mvp-slice-2-angular-reader        c5c8f7d   (#2)
feat/mvp-slice-3-document-api          81ea7ea   (#3, superseded)
feat/mvp-slice-3-import                3683b39   (#4)
feat/mvp-slice-4-progress              d551bcc   (#5)
claude/adaptive-reader-consolidate-slices-gp265f   (#5 + fixes + this doc)
```

`#1 ⊂ #2 ⊂ #4 ⊂ #5 ⊂ consolidation branch` is a strict linear ancestry (verified with `git merge-base --is-ancestor`), so no history rewriting is needed.

1. **Bring the fixes into the PR #5 branch.** Preferred: a plain fast-forward (no force), so #5 carries everything and its CI runs on the fixes:
   `git push origin claude/adaptive-reader-consolidate-slices-gp265f:feat/mvp-slice-4-progress`
   (Alternative if you prefer not to touch that branch: open one PR from the consolidation branch into `feat/mvp-slice-4-progress`.)
2. Wait for both CI jobs (backend, frontend) to be green on PR #5.
3. **Retarget the bases of #2, #4 and #5 to `main`** (#1 already targets `main`) and mark #5 ready for review. #5's diff is now the whole S1–S4 line.
4. **Merge PR #5 with a merge commit** (not squash, not rebase); never merge #1, #2 or #4 individually afterwards. GitHub marks a PR merged when its head commit becomes reachable from **that PR's own base branch**. This holds for #1 (base `main`) but would **not** hold for #2 and #4 while their bases are the slice-1 and slice-2 feature branches, which is why step 3 retargets them to `main` first. (An earlier version of this plan assumed all three would be marked merged automatically; that was wrong for the stacked bases.) Even then it is expected behaviour, not a guarantee: after the merge, check each PR's state and, if one is still open although its head is an ancestor of `main`, close it with a comment linking to #5. Squash or rebase would rewrite the commits and leave the lower PRs open with conflicting diffs.
5. Confirm `main` has the slices and CI is green on `main`.
6. **Close PR #3** as superseded with a comment pointing to this section.
7. **Delete branches** once `main` contains them:

| Branch | Safe to delete | Why |
|---|---|---|
| `feat/mvp-slice-1-backend` | after step 4 | ancestor of `main` |
| `feat/mvp-slice-2-angular-reader` | after step 4 | ancestor of `main` |
| `feat/mvp-slice-3-import` | after step 4 | ancestor of `main` |
| `feat/mvp-slice-4-progress` | after step 4 | merged head of PR #5 |
| `claude/adaptive-reader-consolidate-slices-gp265f` | after step 4 | contents already in `main` (if the fast-forward in step 1 was used) |
| `feat/mvp-slice-3-document-api` | after step 6 | superseded; its distinct tests are ported (table above) |

Do **not** delete any branch that is still the base of an open PR; with step 3 the only remaining base is `main`. Verify each deletion with `git merge-base --is-ancestor origin/<branch> origin/main` before deleting (the check does not apply to `feat/mvp-slice-3-document-api`, which is deliberately not merged).

8. Tick S1–S4 in `IMPLEMENTATION_PLAN.md` (docs-only commit on `main` or the first Slice 5 branch), then start Slice 5 from a fresh branch off `main`.

## Merge and cleanup outcome (2026-11-04)

**Slices 1–4 are merged. Branch cleanup is only partly done.**

| Item | Result |
|---|---|
| Docs corrections before the merge | Pushed as `d347233` (`ARCHITECTURE.md` now says `duplicate_document`; this handoff no longer claims stacked PRs are marked merged automatically). CI on `d347233`: backend ✅ frontend ✅ |
| Retargeted to `main` | PRs #2 and #4 (#5 had been retargeted before; #1 already targeted `main`) |
| Merge | PR #5 merged with a **merge commit** (no squash or rebase), guarded by `expectedHeadSha = d347233`. Final `main` = `80440356e1a9b29490e09d7887cd42da354df515`, parents `0273a67` and `d347233`; its tree equals the CI-verified head |
| CI on `main` at `8044035` | Backend build and tests ✅, Frontend build and tests ✅ |
| PR #1, #2, #4, #5 | `merged` — GitHub marked #1, #2 and #4 merged automatically once their bases were `main` and their heads were ancestors; none had to be closed by hand |
| PR #3 | **Closed, not merged**, as superseded (comment explains what was ported) |
| Slices 1–4 and every consolidation fix in `main` | Verified: all slice commits and fix commits are ancestors of `main`; the fail-closed guard, `SeededCurrentUser` registration, `ThrowOnBadRequest = false`, the `[formGroup]` rename dialog and its spec, the ported tests and both migrations are in `main`'s tree |
| Authentication startup guard | **Unchanged** and still enforced |

### Not done: archival tag and branch deletion

The session could not write tags or delete branches. `git push` of the tag `archive/pr-3-alt-slice-3-backend` was answered with **HTTP 403**, and every `git push --delete` was refused with the same "remote end hung up" signature. This was not retried or worked around. Consequently **nothing was deleted** and **no tag exists**:

| Branch | SHA | State | Safe to delete? |
|---|---|---|---|
| `feat/mvp-slice-1-backend` | `2f50149` | ancestor of `main` | yes |
| `feat/mvp-slice-2-angular-reader` | `c5c8f7d` | ancestor of `main` | yes |
| `feat/mvp-slice-3-import` | `3683b39` | ancestor of `main` | yes |
| `feat/mvp-slice-4-progress` | `d347233` | ancestor of `main` | yes |
| `claude/adaptive-reader-consolidate-slices-gp265f` | `d347233` | ancestor of `main` | yes |
| `feat/mvp-slice-3-document-api` | `81ea7ea` | **not** in `main` | **only after the archival tag is pushed** |

No open PR remains, so no branch is a base of an open PR. To finish, run from a machine with push rights (tags first, then verify, then delete):

```bash
git fetch origin
git tag -a archive/pr-3-alt-slice-3-backend 81ea7eae161ae4c1e776fdcdce23f0bf10783300 -m "Archive of superseded PR #3 (alternative Slice 3 backend); useful tests ported in PR #5"
git push origin archive/pr-3-alt-slice-3-backend
git ls-remote --tags origin archive/pr-3-alt-slice-3-backend
git push origin --delete feat/mvp-slice-1-backend feat/mvp-slice-2-angular-reader feat/mvp-slice-3-import feat/mvp-slice-4-progress claude/adaptive-reader-consolidate-slices-gp265f
git push origin --delete feat/mvp-slice-3-document-api
```

Run the last command only once the `ls-remote` line prints the tag. Until then `81ea7ea` is also reachable through `refs/pull/3/head`.

## Remaining issues

- Archival tag and the six branch deletions above (blocked by the session's push permissions, not by repository state).
- Authentication is absent (Slice 5); the startup guard must stay until it exists.
- No physical-device, Safari or Firefox check yet; the tab-hide check simulated `visibilitychange`.
- `index.html` loads fonts from Google Fonts.
- Branch protection on `main` could not be inspected with the session token.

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
