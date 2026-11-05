# Adaptive Reader

Adaptive Reader is a personal language-learning reader for German and English.

The goal is to turn normal reading into an adaptive learning process: the application should understand the learner's current vocabulary, help with pronunciation and comprehension, simplify difficult passages when needed, and deliberately reuse words that are due for review.

> Status: Slices 1 to 4 (backend, Angular reader, text import, reading progress) are merged. **Slice 5 (password login and a deployable container) is implemented and pending local verification**: the app asks for a password, can be built as one Docker image and run with `docker compose --profile prod`, but the container, the compose profile and a real phone have not been verified yet; see [docs/SLICE5_VERIFICATION.md](docs/SLICE5_VERIFICATION.md). Do not expose it to the internet before that checklist has passed. See [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) for the build order.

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

The MVP is a reader with a vocabulary memory: paste German or English text, read it on a phone or laptop with saved progress, select a word, phrase, or sentence, get a contextual explanation, hear it pronounced, and save it to *Learning* together with the sentence where it was met.

Adaptation to CEFR level, review scheduling, speech recognition, and search over reading history are later roadmap phases. The exact scope, acceptance criteria, and non-goals are in [docs/MVP_SPEC.md](docs/MVP_SPEC.md).

## Documentation

| Document | Purpose |
|---|---|
| [docs/MVP_SPEC.md](docs/MVP_SPEC.md) | What the first release does: scope, workflows, acceptance criteria, edge cases, persisted data |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Backend and frontend structure, domain model, provider boundaries, testing, deployment |
| [docs/DECISIONS.md](docs/DECISIONS.md) | Architecture and product decisions with alternatives and consequences |
| [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) | Vertical slices to build the MVP, plus open decisions |
| [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) | Running the container: configuration, first install, updates, HTTPS proxy, backups, troubleshooting |
| [docs/SLICE5_VERIFICATION.md](docs/SLICE5_VERIFICATION.md) | Checklist for verifying login and the container on macOS and an Android phone |
| [docs/CLOUD_HANDOFF-2026-11-04.md](docs/CLOUD_HANDOFF-2026-11-04.md) | Cloud checkpoint, stacked PR graph, duplicate S3 reconciliation and local verification |
| [docs/PROJECT_VISION.md](docs/PROJECT_VISION.md) | Long-term product vision and feature ideas |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Phases after the MVP and portfolio checkpoints |
| [CLAUDE.md](CLAUDE.md) | Working rules for coding-agent sessions |

## Technology

- ASP.NET Core on .NET 10 (LTS), minimal APIs, EF Core 10, PostgreSQL 17 (Npgsql provider)
- Angular / TypeScript
- Docker Compose for local dependencies and deployment
- xUnit, Testcontainers for integration tests
- One LLM provider for contextual explanations and one TTS provider for pronunciation, both behind domain interfaces with fakes for development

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

The API listens on `http://localhost:5000`. Every endpoint except `/api/health` and the login needs a signed-in session. In Development the password is `development` (set in `appsettings.Development.json`, a local-only default); see [Authentication](#authentication) to choose your own. Use `--launch-profile https` for `https://localhost:5001` (needs `dotnet dev-certs https --trust` once).

Run the web app (second terminal; it proxies `/api` to the API on port 5000):

```bash
cd web
npm ci
npm start
```

Open `http://localhost:4200` and sign in (password `development` unless you changed it). Frontend checks: `npm run build` and `npm test -- --watch=false`.

After changing an API endpoint, refresh the OpenAPI snapshot and the TypeScript types:

```bash
UPDATE_OPENAPI=1 dotnet test tests/AdaptiveReader.Api.Tests --filter OpenApiSnapshotTests
cd web && npm run api:types
```

Try the API directly (the session cookie goes in a jar file):

```bash
curl http://localhost:5000/api/health
curl -i http://localhost:5000/api/documents                       # 401: not signed in
curl -c jar.txt -H 'Content-Type: application/json' -d '{"password":"development"}' http://localhost:5000/api/auth/login
curl -b jar.txt http://localhost:5000/api/me
curl -b jar.txt http://localhost:5000/api/documents
# take an id and a section id from the previous responses:
curl -b jar.txt http://localhost:5000/api/documents/<documentId>
curl -b jar.txt http://localhost:5000/api/documents/<documentId>/sections/<sectionId>
```

The OpenAPI document (Development only, readable without signing in) is at `http://localhost:5000/openapi/v1.json`.

The development connection string is in `src/AdaptiveReader.Api/appsettings.Development.json` and matches `compose.yaml` (user, password, and database `adaptive_reader` / `adaptive_reader_dev`; the container only listens on `127.0.0.1`). Override it with the `ConnectionStrings__Default` environment variable or `dotnet user-secrets`. Never commit real credentials.

To start over with an empty database (the seed runs again on the next start):

```bash
docker compose down -v
```

### Authentication

One password protects the app (MVP_SPEC S14, [DECISIONS D6](docs/DECISIONS.md)). It is configuration, never stored in the database or Git.

- **Development** has the local default `development`. To choose your own, either use user secrets or an environment variable (both override the default):

  ```bash
  dotnet user-secrets set "Auth:Password" "<your password>" --project src/AdaptiveReader.Api
  # or: Auth__Password="<your password>" dotnet run --project src/AdaptiveReader.Api
  ```

- **Any other environment** (Production, Staging) **refuses to start** unless `Auth:Password` is set to at least 12 characters that are not the `.env.example` placeholder. The compose deployment takes it from `AUTH_PASSWORD` in `.env`.
- **Signing in:** open the app and enter the password. The session is an encrypted, `HttpOnly`, `SameSite=Lax` cookie that is `Secure` outside Development and lasts 30 days with sliding renewal. Five login attempts per minute per client IP are allowed. **Sign out** is in the account menu on the library page and on the settings page.
- **Changing the password** signs every session out.
- **Explanation language:** account menu → **Settings** → choose a language (or **Other…** for any language code such as `pl` or `pt-br`) → **Save**. It is stored per user and will be used by the explanations from Slice 8.

### Sample data

The seed imports `samples/de/*.md` and `samples/en/*.md` for the seeded user. Both files are synthetic; provenance is recorded in [samples/README.md](samples/README.md).

### Production container

```bash
cp .env.example .env            # fill in POSTGRES_PASSWORD and AUTH_PASSWORD (see the file)
docker compose --profile prod build app
docker compose --profile prod up -d --wait postgres
docker compose --profile prod run --rm app --migrate     # schema + the single user; never automatic
docker compose --profile prod up -d app                  # http://127.0.0.1:8080, SPA and API on one origin
```

`docker compose up -d` without the profile still starts only PostgreSQL for development. Everything else (HTTPS reverse proxy, updates, backups, troubleshooting) is in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md); the final checks are in [docs/SLICE5_VERIFICATION.md](docs/SLICE5_VERIFICATION.md). `scripts/smoke-container.sh` builds the image and exercises it end to end on a throwaway compose project (CI runs it).

### Database migrations

Migrations live in `src/AdaptiveReader.Core/Persistence/Migrations`. To add one (needs `dotnet tool install --global dotnet-ef`; no database connection is required):

```bash
dotnet ef migrations add <Name> --project src/AdaptiveReader.Core --startup-project src/AdaptiveReader.Api --output-dir Persistence/Migrations
```

## Tests

```bash
# Unit tests: text normalisation, section and sentence splitting, importer. No Docker needed.
dotnet test tests/AdaptiveReader.Core.Tests

# Integration tests: the real API against a PostgreSQL container started by Testcontainers. Docker must be running.
dotnet test tests/AdaptiveReader.Api.Tests
# Without Docker, point them at a disposable PostgreSQL database instead (they migrate it and write to it):
TEST_POSTGRES_CONNECTION="Host=localhost;Port=5432;Database=ar_tests;Username=...;Password=..." dotnet test tests/AdaptiveReader.Api.Tests

# Everything
dotnet test AdaptiveReader.sln
```

CI (`.github/workflows/ci.yml`) restores, builds, and runs both test projects and the frontend checks, and smoke-tests the production container, on pull requests and on pushes to `main`.

## Repository layout

```text
src/AdaptiveReader.Api        host, endpoints, authentication, SPA hosting, DI, OpenAPI
src/AdaptiveReader.Core       Users, Library and Reading modules, EF Core context and migrations, seed
src/AdaptiveReader.Providers  placeholder for the LLM and TTS adapters (Slices 8 and 9)
tests/                        Core.Tests (unit), Api.Tests (Testcontainers integration)
web/                          Angular app
Dockerfile, compose.yaml      production image; PostgreSQL (dev) and the `prod` profile
scripts/                      container smoke test
samples/                      synthetic sample texts used by the development seed
docs/                         product and architecture documentation
```

## Portfolio intent

Adaptive Reader is also intended to demonstrate full-stack engineering in a real product context: domain modelling for a learning domain, clear API contracts, database design, AI integration with explicit boundaries and versioned output, automated testing, and architectural trade-offs made deliberately.
