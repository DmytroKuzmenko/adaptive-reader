# Adaptive Reader

Adaptive Reader is a personal language-learning reader for German and English.

The goal is to turn normal reading into an adaptive learning process: the application should understand the learner's current vocabulary, help with pronunciation and comprehension, simplify difficult passages when needed, and deliberately reuse words that are due for review.

> Status: documentation and implementation planning are complete; application code has not been started. See [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) for the build order.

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
| [docs/PROJECT_VISION.md](docs/PROJECT_VISION.md) | Long-term product vision and feature ideas |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Phases after the MVP and portfolio checkpoints |
| [CLAUDE.md](CLAUDE.md) | Working rules for coding-agent sessions |

## Technology

- ASP.NET Core (current LTS), minimal APIs, EF Core, PostgreSQL
- Angular / TypeScript
- Docker Compose for local dependencies and deployment
- xUnit, Testcontainers for integration tests
- One LLM provider for contextual explanations and one TTS provider for pronunciation, both behind domain interfaces with fakes for development

The architecture is a modular monolith. Technologies are added when a requirement justifies them, not for their own sake; see [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Design principle

AI supports the learning workflow; it is not the product. Deterministic data (documents, reading progress, vocabulary state, encounters) is kept separate from probabilistic AI output, which is never treated as authoritative: explanations are stored with provider, model, and prompt version; generated audio clips are stored with provider and voice.

## Run locally

Not yet available. The first implementation slice adds this section together with the code.

## Portfolio intent

Adaptive Reader is also intended to demonstrate full-stack engineering in a real product context: domain modelling for a learning domain, clear API contracts, database design, AI integration with explicit boundaries and versioned output, automated testing, and architectural trade-offs made deliberately.
