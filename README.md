# Adaptive Reader

[![CI](https://github.com/DmytroKuzmenko/adaptive-reader/actions/workflows/ci.yml/badge.svg)](https://github.com/DmytroKuzmenko/adaptive-reader/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Angular](https://img.shields.io/badge/Angular-22-DD0031)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-336791)

**A reader for German and English books that explains a word in the sentence where you met it, says it aloud, and remembers it for you.** Built as a daily tool by its author and as a portfolio project for full-stack .NET with production-minded AI integration.

<p align="center">
  <img src="docs/images/demo.webp" width="360" alt="Animated demo: a German text is opened from the library, the word störte is tapped and saved under its dictionary form stören, and the vocabulary shows it with the sentence it came from">
</p>

Opening a text, saving a word under its dictionary form, and finding it in the vocabulary with its sentence. Explanations are left out: the recording runs without a language model ([how it is recorded](docs/demo/README.md)).

| Reading, with the action sheet | Vocabulary | Every place a word was met |
|---|---|---|
| ![Reader](docs/images/reader.png) | ![Vocabulary](docs/images/vocabulary.png) | ![Vocabulary item](docs/images/vocabulary-item.png) |

## What it does

- **Read real books.** Paste text or upload an EPUB; chapters come from the book's table of contents, sentences from a rule-based, lossless splitter. Reading position is saved per document. The layout is made for phones.
- **Explain in context.** Tap a word, select a phrase, or take the whole sentence: a language model explains it *as used in this sentence* (headword, part of speech, meaning here, translation, a simple paraphrase, a grammar note), streamed field by field, in the reader's own language.
- **Hear it.** Text-to-speech for the selection or the sentence, at normal or slow speed; each text is generated once and cached.
- **Keep it.** Save a word or phrase with the sentence it came from; the vocabulary page shows every encounter and jumps back into the book. Only an explicit save copies AI suggestions into your data.
- **Know what it costs.** Tokens, latency, cache hits, and explanation cost per month, from the database (speech is counted in characters; its cost is not reported); traces of every model call via OpenTelemetry.
- **Measure quality.** An offline evaluation harness scores explanations on 44 German and English cases per model and prompt version.

Out of scope for now (see [ROADMAP](docs/ROADMAP.md)): adapting texts to a CEFR level, review scheduling, speech recognition, search over reading history.

## Architecture

```mermaid
flowchart LR
  subgraph Browser
    SPA["Angular SPA<br/>signals, standalone components"]
  end
  subgraph App["ASP.NET Core 10 (one container)"]
    API["Minimal APIs<br/>cookie auth, ProblemDetails, SSE"]
    Core["Core modules<br/>Library · Reading · Vocabulary<br/>Explanations · Speech · Usage"]
    Prov["Providers<br/>the only place for vendor SDKs"]
  end
  DB[("PostgreSQL<br/>text, vocabulary,<br/>stored AI output, audio")]
  LLM["OpenRouter<br/>(language models)"]
  TTS["Soniox<br/>(text-to-speech)"]
  OTel["OTLP collector<br/>(optional)"]
  SPA -- "JSON / SSE" --> API --> Core --> DB
  Core -- "IExplanationProvider<br/>ITextToSpeechProvider" --> Prov
  Prov --> LLM
  Prov --> TTS
  App -. traces, metrics .-> OTel
```

A modular monolith: `Api → Core`, `Api → Providers → Core`; Core never references a vendor SDK. Deterministic data (documents, sentences, progress, vocabulary, encounters) is separate from probabilistic AI output, which is stored with its provider, model, and prompt version and never treated as authoritative ([ARCHITECTURE](docs/ARCHITECTURE.md), [DECISIONS](docs/DECISIONS.md): 20 recorded decisions with alternatives).

## AI engineering at a glance

| Concern | How it is handled | Where |
|---|---|---|
| Provider boundary | Domain interfaces in Core; one adapter each (OpenRouter over `Microsoft.Extensions.AI` `IChatClient`, Soniox over `HttpClient`); fakes for tests and development | [ARCHITECTURE §6](docs/ARCHITECTURE.md), D8, D15 |
| Structured output | Strict JSON schema, validation, invalid output retried once | `ExplanationPrompts`, `ExplanationContentParser` |
| Streaming | Server-Sent Events with complete fields only, `reset` when the second attempt starts | MVP_SPEC S12 |
| Resilience | At most two attempts around the whole streamed operation, per-attempt timeout, SDK retries off (tested) | `ChatClientExplanationProvider` |
| AI output as data | Stored with provider, model, prompt version, tokens, latency, cost; never copied into vocabulary without the user | ARCHITECTURE §5, D7 |
| Caching | Sentence-local cache key including the prompt version; cache hits counted per request | `ExplanationCacheKey`, S16 |
| Cost | Per call: reported by OpenRouter, or estimated from a price table; monthly usage in the app | `PricingOptions`, *Settings → AI usage* |
| Observability | OpenTelemetry: GenAI semantic-convention spans for model calls, own spans and metrics, OTLP export on demand | D16 |
| Quality | Offline evaluation: 44 synthetic German/English cases, deterministic checks plus an LLM judge, Markdown reports | [evals/](evals/README.md), D17 |
| Abuse and cost safety | Public demo answers only from pre-generated rows; a cache miss is 503, never a model call; writes refused; per-IP rate limit | MVP_SPEC S17 |

## Engineering

- **Tests:** 223 backend unit tests (text splitting, EPUB conversion, cache keys, parsers, pricing), 233 integration tests against a real PostgreSQL in Testcontainers (every endpoint, ownership, error codes, demo mode, provider adapters against stub HTTP with hand-written fixtures), 33 for the evaluation harness, 139 Angular tests. No test calls a real model.
- **CI** (GitHub Actions): build and tests for backend and frontend, an OpenAPI snapshot that keeps the generated TypeScript types honest, an evaluation run against the fake provider, and a production image build. A manual workflow runs evaluations against real models.
- **Delivery:** one multi-stage Docker image (Angular build → .NET publish → non-root runtime), Docker Compose with a one-shot migration service, a reverse-proxy-ready configuration, and a read-only public demo mode.
- **Process:** built in vertical slices, each with its tests and acceptance criteria ([IMPLEMENTATION_PLAN](docs/IMPLEMENTATION_PLAN.md)); behaviour lives in [MVP_SPEC](docs/MVP_SPEC.md).

## Status

The MVP (12 slices) is implemented. Two things wait for API keys: the first evaluation report with real models (which also chooses the production model) and the live check of the Soniox voices. Until then the app runs end to end with fake providers in Development; in Production (the Docker image) a `Fake` provider hides explanations or audio, except in the public demo.

## Limitations

- **AI quality is not measured.** There is no evaluation report with a real model yet ([evals/reports](evals/reports/README.md)).
- **Speech is untested against the real service.** The Soniox adapter has only been tested against a stub; no voices are chosen.
- **No AI spending cap outside the demo.** The app does not limit explanation or speech requests or their cost; set a limit at the provider.
- **No recorded check on a real phone.** Phone use has been checked in emulated Chromium (Pixel 7); there is no record of a check in Safari or Firefox.
- **Fonts come from Google Fonts.** Opening the app sends requests to Google's servers; offline, icons appear as text.
- **Not production software.** A personal project with a single password and one owner account; the app sets no security headers such as CSP or HSTS.

## Documentation

| Document | Purpose |
|---|---|
| [docs/MVP_SPEC.md](docs/MVP_SPEC.md) | What the first release does: stories S1–S17, workflows, acceptance criteria, edge cases |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Structure, domain model, provider boundaries, testing, deployment |
| [docs/DECISIONS.md](docs/DECISIONS.md) | Architecture and product decisions with alternatives and consequences |
| [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) | The slices, with tests, acceptance criteria, and what was verified |
| [evals/README.md](evals/README.md) | How explanation quality is measured |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Candidates after the MVP, behind a usefulness filter |
| [docs/PROJECT_VISION.md](docs/PROJECT_VISION.md) | Long-term product vision |
| [CLAUDE.md](CLAUDE.md) | Working rules for coding-agent sessions |

## Run locally

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download), Node.js 22 (22.22.3 or later) with npm, and Docker (for PostgreSQL and the integration tests).

```bash
# 1. Start PostgreSQL (data lives in the named volume `postgres-data`)
docker compose up -d

# 2. Run the API; in Development it applies the migrations and seeds the sample documents when the database is empty
dotnet run --project src/AdaptiveReader.Api
```

The API listens on `http://localhost:5000`. The development password is `dev` (set in `appsettings.Development.json`; override it with the `Auth__Password` environment variable, or with `dotnet user-secrets set Auth:Password <value> --project src/AdaptiveReader.Api`).

Outside Development the API refuses to start without `Auth:Password`. Use `--launch-profile https` for `https://localhost:5001` (needs `dotnet dev-certs https --trust` once).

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

## Explanations (AI)

*Explain* in the reader sends the selected word, phrase, or sentence with its neighbouring sentences to a language model and streams a structured answer back (headword, part of speech, meaning here, translation, a simple paraphrase, a grammar note), written in the explanation language from *Settings*. Results are stored with provider, model, and prompt version, and the same selection in the same sentence is answered from the database the next time. See [MVP_SPEC S12](docs/MVP_SPEC.md) and [ARCHITECTURE §6.1](docs/ARCHITECTURE.md).

The provider is chosen in `Providers:Explanation`:

| `Type` | Use | Settings |
|---|---|---|
| `Fake` (default) | development and tests, no API key | none; answers are canned `[fake] …` text |
| `OpenRouter` | real explanations with paid models (DECISIONS D19) | `ApiKey` (secret), `Model` as `vendor/model`, optionally `ZeroDataRetention` |
| `OpenAI` | a direct OpenAI account | `ApiKey` (secret), `Model`, optionally `BaseUrl` |

Without a key, Development uses the fake explanations; in Production, `Fake` hides the feature (the API answers 503), except in the public demo. With OpenRouter, every request asks only for providers that honour the JSON schema and do not collect data for training, and the cost OpenRouter reports is stored per call. To use it:

```bash
dotnet user-secrets set Providers:Explanation:Type OpenRouter --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Explanation:Model <vendor/model> --project src/AdaptiveReader.Api
dotnet user-secrets set Providers:Explanation:ApiKey <key> --project src/AdaptiveReader.Api
```

In Docker the same settings are the `EXPLANATION_*` variables in `.env` (see `.env.example`).

OpenRouter reports the cost of each call itself. For a direct OpenAI account, add the model's prices to `Providers:Pricing:Models` (USD per million input and output tokens, from the vendor's price page); without a price usage shows "no price".

### Pronunciation

*Listen* in the action sheet plays the selection or the whole sentence, at normal or slow speed (applied by the browser, so one clip serves both). Clips are generated once per text and voice and stored. Without a key, the fake returns a short silent clip in Development; in Production, `Fake` hides the feature, as for explanations. Soniox (DECISIONS D19):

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

## Public demo

A public instance runs the same image in a read-only mode (MVP_SPEC S17): visitors enter without a password, the sample texts are the only documents, writes return 403 `demo_read_only`, and explanations and audio come only from rows generated in advance, so no visitor can cause a model call. Requests are rate-limited per IP.

```bash
# 1. Once, with real providers and DEMO_ENABLED=false: seed the samples and pre-generate the planned explanations
#    and audio (samples/demo-warmup.json); the planned words are saved, so the demo underlines them.
#    It refuses Fake providers; --allow-fake-providers overrides that for a local try-out only.
docker compose --profile prod run --rm app --demo-warmup
# 2. Then serve it read-only, without any provider keys (provider types and voices stay as in step 1).
DEMO_ENABLED=true DEMO_REPOSITORY_URL=https://github.com/<owner>/adaptive-reader docker compose --profile prod up -d
```

Never enable the demo on your own instance, and never point it at a database with your own texts.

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

CI (`.github/workflows/ci.yml`) restores, builds, and runs the three backend test projects and an evaluation against the fake provider, on pull requests and on pushes to `main`. It also builds and tests the frontend and builds the production image.

## Repository layout

```text
src/AdaptiveReader.Api        host, endpoints, cookie auth, demo mode, DI, OpenAPI, SPA hosting in the image
src/AdaptiveReader.Core       Users, Library, Reading, Vocabulary, Explanations, Speech and Usage modules, EF Core context and migrations, seed
src/AdaptiveReader.Providers  LLM adapter over Microsoft.Extensions.AI (OpenRouter / OpenAI); Soniox text-to-speech adapter
tests/                        Core.Tests (unit), Api.Tests (Testcontainers integration), Evals.Tests
evals/                        offline evaluation of explanation quality: harness, dataset, reports
web/                          Angular app
samples/                      synthetic sample texts used by the development seed
docs/                         product and architecture documentation
Dockerfile, compose.yaml      production image; PostgreSQL for development, the full stack under the `prod` profile
```

## License

The source is available for review only. No license is granted: all rights reserved.
