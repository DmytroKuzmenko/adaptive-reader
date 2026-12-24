# CLAUDE.md

Guidance for Claude Code sessions working in this repository.

## What this project is

Adaptive Reader is a personal language-learning reader for German and English, built as a real tool for its author and as a Senior .NET full-stack portfolio project. Core idea: reading material should adapt to the learner, and the learner model should improve through reading. The current release target is the MVP: a reader with saved vocabulary, contextual AI explanations, and TTS. Adaptation, review scheduling, STT, and search come later.

## Read before implementing

1. `docs/MVP_SPEC.md` — what the product does now, acceptance criteria, edge cases. Source of truth for behaviour.
2. `docs/ARCHITECTURE.md` — structure, domain model, provider boundaries, testing, configuration.
3. `docs/IMPLEMENTATION_PLAN.md` — the slice you are implementing, with its tests and acceptance criteria.
4. `docs/DECISIONS.md` — why things are the way they are. Check it before proposing a different approach.
5. `docs/PROJECT_VISION.md` and `docs/ROADMAP.md` — long-term context only; do not implement from them.

## Working rules

- Implement only the requested slice from `docs/IMPLEMENTATION_PLAN.md`. Do not start the next slice, and do not add code "for later phases".
- Preserve the product concept. Do not turn this into a generic flashcard or chat-with-documents app.
- Keep the repository runnable at the end of every change: build, tests, and the README "Run locally" steps must work.
- Do not introduce infrastructure or libraries without a concrete requirement in the current slice. No queues, workers, caches, message buses, vector stores, mediator or CQRS frameworks, generic repositories, or extra layers.
- Prefer straightforward ASP.NET Core (minimal APIs, EF Core used directly, options pattern) and straightforward Angular (standalone components, signals, thin HTTP services).
- Do not silently change domain behaviour. If the spec is ambiguous or wrong, say so and update `docs/MVP_SPEC.md` in the same change; if it is a decision, add a record to `docs/DECISIONS.md`.
- Update tests with behaviour changes. Every slice names its tests; a behaviour without a test is not done.
- Update documentation when an architectural decision changes. Docs and code must not disagree.
- Never commit secrets. Keys and passwords come from user secrets or environment variables; `.env` is git-ignored.
- Use only synthetic text or text with an explicit provenance note stating its public-domain or licence status in samples and tests. An author's death year is not proof; name the source.
- Generated AI output is never authoritative deterministic state. Store explanations with provider, model, and prompt version, and audio clips with provider and voice; let only explicit user actions copy values into vocabulary data.
- Avoid speculative abstractions: one real provider per interface, a service class only where there is behaviour, no interfaces with a single implementation except the provider boundaries and `ICurrentUser`.
- Do not refactor unrelated code during a focused feature task. Note improvements in the PR description instead.
- Every query that touches user data filters by `ICurrentUser`. Other users' resources return 404.
- Errors are ProblemDetails with a stable `code`. Do not invent new codes without adding them to the shared list.

## Repository map (once code exists)

```text
src/AdaptiveReader.Api        host, endpoints, auth, DI, SPA hosting
src/AdaptiveReader.Core       modules (Users, Library, Reading, Vocabulary, Explanations, Speech), EF Core, provider interfaces, fakes
src/AdaptiveReader.Providers  real LLM and TTS adapters; the only place vendor SDKs may appear
tests/                        Core.Tests (unit), Api.Tests (Testcontainers integration), Evals.Tests
evals/                        offline evaluation harness, datasets, committed reports (from Slice 9)
web/                          Angular app
samples/                      synthetic sample texts for the development seed
docs/                         product and architecture documentation
```

Dependency graph: `Api → Core` and `Api → Providers → Core`. Nothing references `Api`. `Core` never references vendor AI or TTS SDKs.

## Definition of done for a slice

See "Definition of done for every slice" in `docs/IMPLEMENTATION_PLAN.md`, then tick the slice's checkbox there.
