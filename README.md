# Adaptive Reader

Adaptive Reader is a personal language-learning reader for German and English.

The goal is to turn normal reading into an adaptive learning process: the application should understand the learner's current vocabulary, help with pronunciation and comprehension, simplify difficult passages when needed, and deliberately reuse words that are due for review.

> Status: the backend walking skeleton (Slice 1), the Angular reader (Slice 2), text import (Slice 3) and reading progress (Slice 4) are implemented: the API serves two synthetic sample documents from PostgreSQL and the web app lets you browse and read them. You can paste texts, rename and delete them, and your reading position is saved and restored. See [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) for the build order.

## Core idea

> Reading material should adapt to the learner, and the learner model should improve through reading.

A traditional reader shows text. Adaptive Reader should also answer questions such as:

- What does this word mean in this specific sentence?
- How is this word or sentence pronounced?
- Have I seen this word before, and where?
- Which words in this chapter are probably new for me?
- Can this paragraph be rewritten at B1/B2 level without losing the meaning?
- Can the next adapted text naturally reuse vocabulary I am learning?

The product is intended to be useful as a real everyday tool, not only as an AI demonstration.

## What the first release does

The MVP is a reader with a vocabulary memory: paste German or English text or upload an EPUB book, read it on a phone or laptop with saved progress, select a word, phrase, or sentence, get a contextual explanation streamed into the reader, hear it pronounced, and save it to *Learning* together with the sentence where it was met.

Adaptation to CEFR level, review scheduling, speech recognition, and search over reading history are later roadmap phases. The exact scope, acceptance criteria, and non-goals are in [docs/MVP_SPEC.md](docs/MVP_SPEC.md).

## Documentation

| Document | Purpose |
|---|---|
| [docs/MVP_SPEC.md](docs/MVP_SPEC.md) | What the first release does: scope, workflows, acceptance criteria, edge cases, persisted data |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Backend and frontend structure, domain model, provider boundaries, testing, deployment |
| [docs/DECISIONS.md](docs/DECISIONS.md) | Architecture and product decisions with alternatives and consequences |
| [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) | Vertical slices to build the MVP, plus open decisions |
| [docs/CLOUD_HANDOFF-2026-11-04.md](docs/CLOUD_HANDOFF-2026-11-04.md) | Cloud checkpoint, stacked PR graph, duplicate S3 reconciliation and local verification |
| [docs/PROJECT_VISION.md](docs/PROJECT_VISION.md) | Long-term product vision and feature ideas |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Phases after the MVP and portfolio checkpoints |
| [CLAUDE.md](CLAUDE.md) | Working rules for coding-agent sessions |

## Technology

- ASP.NET Core on .NET 10 (LTS), minimal APIs, EF Core 10, PostgreSQL 17 (Npgsql provider)
- Angular / TypeScript
- Docker Compose for local dependencies and deployment
- xUnit, Testcontainers for integration tests
- `Microsoft.Extensions.AI` for contextual explanations (paid models through OpenRouter; a fake provider without a key) and Soniox text-to-speech for pronunciation (Slice 11), both behind domain interfaces with fakes for tests
- OpenTelemetry for provider calls and an offline evaluation harness with committed reports (planned, Slice 9)

The architecture is a modular monolith. Technologies are added when a requirement justifies them, not for their own sake; see [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Design principle

AI supports the learning workflow; it is not the product. Deterministic data (documents, reading progress, vocabulary state, encounters) is kept separate from probabilistic AI output, which is never treated as authoritative: explanations are stored with provider, model, and prompt version; generated audio clips are stored with provider and voice.

## Run locally

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download), Node.js 22 with npm, and Docker (for PostgreSQL and the integration tests).

```bash
# 1. Start PostgreSQL (data lives in the named volume `postgres-data`)
docker compose up -d

# 2. Run the API; in Development it applies the migrations and seeds the sample documents when the database is empty
dotnet run --project src/AdaptiveReader.Api
```

The API listens on `http://localhost:5000`. The development password is `dev` (set in `appsettings.Development.json`; override it with `dotnet user-secrets set Auth:Password <value> --project src/AdaptiveReader.Api`). Outside Development the API refuses to start without `Auth:Password`. Use `--launch-profile https` for `https://localhost:5001` (needs `dotnet dev-certs https --trust` once).

Run the web app (second terminal; it proxies `/api` to the API on port 5000):

```bash
cd web
npm ci
npm start
```

Open `http://localhost:4200` and sign in with the password. Frontend checks: `npm run build` and `npm test -- --watch=false`.

After changing an API endpoint, refresh the OpenAPI snapshot and the TypeScript types:

```bash
UPDATE_OPENAPI=1 dotnet test tests/AdaptiveReader.Api.Tests --filter OpenApiSnapshotTests
cd web && npm run api:types
```

Try the API directly:

```bash
curl http://localhost:5000/api/health
# every other endpoint needs the auth cookie: sign in once and keep it in a cookie jar
curl -c cookies.txt -H 'Content-Type: application/json' -d '{"password":"dev"}' http://localhost:5000/api/auth/login
curl -b cookies.txt http://localhost:5000/api/documents
# take an id and a section id from the previous responses:
curl -b cookies.txt http://localhost:5000/api/documents/<documentId>
curl -b cookies.txt http://localhost:5000/api/documents/<documentId>/sections/<sectionId>
```

The OpenAPI document (Development only) is at `http://localhost:5000/openapi/v1.json`.

The development connection string is in `src/AdaptiveReader.Api/appsettings.Development.json` and matches `compose.yaml` (user, password, and database `adaptive_reader` / `adaptive_reader_dev`; the container only listens on `127.0.0.1`). Override it with the `ConnectionStrings__Default` environment variable or `dotnet user-secrets`. Never commit real credentials.

To start over with an empty database (the seed runs again on the next start):

```bash
docker compose down -v
```

### Sample data

The seed imports `samples/de/*.md` and `samples/en/*.md` for the seeded user. Both files are synthetic; provenance is recorded in [samples/README.md](samples/README.md).

### Database migrations

Migrations live in `src/AdaptiveReader.Core/Persistence/Migrations`. To add one (needs `dotnet tool install --global dotnet-ef`; no database connection is required):

```bash
dotnet ef migrations add <Name> --project src/AdaptiveReader.Core --startup-project src/AdaptiveReader.Api --output-dir Persistence/Migrations
```

## AI engineering at a glance

| Concern | How it is handled | Where |
|---|---|---|
| Provider boundary | Domain interface in Core; one adapter over `Microsoft.Extensions.AI` `IChatClient`; a fake for tests | [ARCHITECTURE §6](docs/ARCHITECTURE.md), D8, D15 |
| Structured output | Strict JSON schema, validation, invalid output retried once | `ExplanationPrompts`, `ExplanationContentParser` |
| Streaming | Server-Sent Events with complete fields only, `reset` when the second attempt starts | MVP_SPEC S12 |
| Resilience | At most two attempts around the whole streamed operation, per-attempt timeout, SDK retries off (tested) | `ChatClientExplanationProvider` |
| AI output as data | Stored with provider, model, prompt version, tokens, latency, cost; never copied into vocabulary without the user | ARCHITECTURE §5, D7 |
| Caching | Sentence-local cache key including the prompt version; cache hits counted per request | `ExplanationCacheKey`, S16 |
| Cost | Per call: reported by OpenRouter, or estimated from a price table; monthly usage in the app | `PricingOptions`, *Settings → AI usage* |
| Observability | OpenTelemetry: GenAI semantic-convention spans for model calls, own spans and metrics, OTLP export on demand | D16 |
| Quality | Offline evaluation: 44 synthetic German/English cases, deterministic checks plus an LLM judge, Markdown reports | [evals/](evals/README.md), D17 |

## Explanations (AI)

*Explain* in the reader sends the selected word, phrase, or sentence with its neighbouring sentences to a language model and streams a structured answer back (headword, part of speech, meaning here, translation, a simple paraphrase, a grammar note), written in the explanation language from *Settings*. Results are stored with provider, model, and prompt version, and the same selection in the same sentence is answered from the database the next time. See [MVP_SPEC S12](docs/MVP_SPEC.md) and [ARCHITECTURE §6.1](docs/ARCHITECTURE.md).

The provider is chosen in `Providers:Explanation`:

| `Type` | Use | Settings |
|---|---|---|
| `Fake` (default) | development and tests, no API key | none; answers are canned `[fake] …` text |
| `OpenRouter` | real explanations with paid models (DECISIONS D19) | `ApiKey` (secret), `Model` as `vendor/model`, optionally `ZeroDataRetention` |
| `OpenAI` | a direct OpenAI account | `ApiKey` (secret), `Model`, optionally `BaseUrl` |

Without a key the app works fully, but explanations are the fake ones. With OpenRouter, every request asks only for providers that honour the JSON schema and do not collect data for training, and the cost OpenRouter reports is stored per call. To use it:

```bash
dotnet user-secrets set Providers:Explanation:Type OpenRouter --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Explanation:Model <vendor/model> --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Explanation:ApiKey <key> --project src/AdaptiveReader.Api
```

In Docker the same settings are the `EXPLANATION_*` variables in `.env` (see `.env.example`).

OpenRouter reports the cost of each call itself. For a direct OpenAI account, add the model's prices to `Providers:Pricing:Models` (USD per million input and output tokens, from the vendor's price page); without a price usage shows "no price".

### Pronunciation

*Listen* in the action sheet plays the selection or the whole sentence, at normal or slow speed (applied by the browser, so one clip serves both). Clips are generated once per text and voice and stored. Without a key the fake returns a short silent clip. Soniox (DECISIONS D19):

```bash
dotnet user-secrets set Providers:Speech:Type Soniox --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Speech:ApiKey <key> --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Speech:Voices:de <voice> --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Speech:Voices:en <voice> --project src/AdaptiveReader.Api
```

Choose the voices by listening; the same voice can speak every language. In Docker use the `SPEECH_*` variables in `.env`.

### Traces and metrics

```bash
docker compose --profile observability up -d dashboard
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet run --project src/AdaptiveReader.Api
```

Open `http://localhost:18888`: API requests, the `explanation` span (cache hit, tokens, cost), the model call with GenAI attributes (no prompt text), and the `adaptive_reader.*` metrics. Without the variable nothing is exported.

## Deploy

The production image contains the API and the built Angular app and serves both on one port. It is meant for a small VPS with Docker Compose and a TLS reverse proxy (for example Caddy) in front.

```bash
cp .env.example .env        # then set AUTH_PASSWORD and POSTGRES_PASSWORD
docker compose --profile prod up -d --build
```

This builds the image, starts PostgreSQL, runs the one-shot `migrate` service (`--migrate`: applies migrations, creates the owner user, exits), and then starts `app` on `127.0.0.1:${APP_PORT}` (default 8080). Run the same command after `git pull` to deploy a new version; migrations run before the new app starts.

- **Reverse proxy.** Terminate TLS in the proxy and forward to `127.0.0.1:8080`, for example with the Caddyfile line `reader.example.com { reverse_proxy 127.0.0.1:8080 }`. The app trusts `X-Forwarded-For`/`-Proto` only from Docker's private bridge networks (`TRUSTED_PROXY_NETWORKS` in `.env`), so the login rate limit sees the real client address. The auth cookie is always `Secure` in production, so the app must be reached over HTTPS.
- **Sessions** survive redeploys: the keys that sign the cookie live in the `app-keys` volume.
- **Backups.** The data is in the `postgres-data` volume. Back it up from a host cron job, for example `docker compose exec -T postgres pg_dump -U adaptive_reader adaptive_reader | gzip > backup-$(date +%F).sql.gz`, and copy the file off the server.
- **Logs**: `docker compose --profile prod logs -f app` (JSON lines).

## Tests

```bash
# Unit tests: text normalisation, section and sentence splitting, importer. No Docker needed.
dotnet test tests/AdaptiveReader.Core.Tests

# Integration tests: the real API against a PostgreSQL container started by Testcontainers. Docker must be running.
dotnet test tests/AdaptiveReader.Api.Tests

# Everything
dotnet test AdaptiveReader.sln

# Evaluation harness (no model needed; see evals/README.md for real-model runs)
dotnet test tests/AdaptiveReader.Evals.Tests
```

CI (`.github/workflows/ci.yml`) restores, builds, and runs both test projects on pull requests and on pushes to `main`.

## Repository layout

```text
src/AdaptiveReader.Api        host, endpoints, cookie auth, DI, OpenAPI, SPA hosting in the image
src/AdaptiveReader.Core       Users and Library modules, EF Core context and migrations, seed
src/AdaptiveReader.Providers  LLM adapter over Microsoft.Extensions.AI (OpenRouter / OpenAI); TTS adapter arrives in Slice 11
tests/                        Core.Tests (unit), Api.Tests (Testcontainers integration), Evals.Tests
evals/                        offline evaluation of explanation quality: harness, dataset, reports
web/                          Angular app
samples/                      synthetic sample texts used by the development seed
docs/                         product and architecture documentation
Dockerfile, compose.yaml      production image; PostgreSQL for development, the full stack under the `prod` profile
```

## Portfolio intent

Adaptive Reader is also intended to demonstrate full-stack engineering in a real product context: domain modelling for a learning domain, clear API contracts, database design, AI integration with explicit boundaries and versioned output, streaming structured output, cost tracking and offline evaluation of model quality, automated testing, and architectural trade-offs made deliberately.
