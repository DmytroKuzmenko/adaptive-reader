# Adaptive Reader Roadmap

This roadmap is intentionally conservative. The goal is to reach a useful product quickly and keep advanced AI ideas from blocking the first working version.

## Phase 0: foundation

Goal: establish a clean project skeleton without overengineering.

- ASP.NET Core backend
- Angular frontend
- PostgreSQL
- Docker-based local development
- basic CI: build, tests, formatting / analyzers
- initial domain model
- sample public-domain or synthetic texts

Success criterion:

> A new developer can clone the repository, start the application, and open a sample document.

---

## Phase 1: useful reader MVP

Goal: make the application usable for everyday reading before adding complex AI features.

### Documents

- paste or import text
- document library
- chapters / sections where available
- reading progress

### Reader

- responsive/mobile-first reading view
- select word / phrase / sentence
- save current reading position

### Vocabulary

- save a selected word or phrase
- states: new / learning / known
- show encounters in context
- basic list and search

### Language help

- contextual explanation for selected text
- optional translation
- TTS for selected word or sentence

### Testing

- domain unit tests
- API integration tests
- database integration tests where useful

Success criterion:

> The application is already useful for reading German or English texts, looking up difficult passages, hearing pronunciation, and collecting vocabulary.

---

## Phase 2: adaptive reading

Goal: make the reader aware of the learner's level and vocabulary.

- target CEFR level in language profile
- passage simplification / adaptation
- original / adapted / side-by-side view
- vocabulary-aware adaptation
- highlight likely unknown words
- cache AI-derived adaptations
- track model / prompt version used to generate output

Important constraint:

Adaptation should preserve meaning. Names, numbers, dates, and key facts should not silently change.

Possible evaluation dataset:

- a fixed set of German and English passages
- expected facts that must remain present
- vocabulary and sentence-complexity measurements before and after adaptation

Success criterion:

> A learner can take text that is slightly above their level and obtain a useful easier version without losing access to the original.

---

## Phase 3: review loop

Goal: connect reading with deliberate vocabulary review.

- review queue
- spaced-repetition scheduling
- record review results
- show words encountered again while reading
- use due words in generated examples
- generate short review texts using selected vocabulary

Potential learning loop:

```text
Read
  ↓
Encounter unfamiliar word
  ↓
Save / learn
  ↓
Review later
  ↓
Encounter again in authentic text
  ↓
Increase familiarity
```

Success criterion:

> Vocabulary collected during reading returns later in review and then reappears in meaningful context.

---

## Phase 4: listening and pronunciation practice

Goal: extend reading into active speaking and listening.

- configurable TTS voice and speed
- repeat / sentence loop
- shadowing mode
- microphone recording
- STT transcription
- compare spoken text with target sentence
- focused pronunciation feedback where technically justified

Do not claim phonetic precision that the selected STT / speech service cannot actually provide.

Success criterion:

> The learner can repeatedly listen to and speak a sentence without leaving the reading workflow.

---

## Phase 5: semantic learning history

Goal: make previous reading material reusable as a personal knowledge base.

Start with conventional search:

- full-text search over documents
- word / phrase encounters
- previous explanations

Only then evaluate embeddings / hybrid search for questions such as:

- Where have I seen this idea before?
- Find passages similar to this one.
- Show previous examples of this word in a similar meaning.

Possible later RAG layer:

- answer questions over the user's imported learning materials
- return source passages / citations
- abstain when retrieval confidence is poor

Success criterion:

> Semantic retrieval demonstrably improves useful search cases compared with conventional search.

---

## Phase 6: personal adaptation model

Goal: move beyond a static CEFR level toward a learner-specific difficulty model.

Possible signals:

- vocabulary familiarity
- reading speed
- number of lookups per paragraph
- repeated encounters
- review success
- topic familiarity

Possible future feature:

> Adapt this chapter so that approximately 95% of the running vocabulary is already familiar while introducing a controlled set of learning words.

This phase should only be attempted once enough real usage data exists.

---

# Suggested first implementation slice

A small but presentable first release could include only:

```text
1. Import/paste German or English text
2. Read it in a clean responsive UI
3. Select a word or sentence
4. Get contextual explanation
5. Play pronunciation via TTS
6. Add a word to Learning
7. View saved vocabulary and source sentences
8. Persist reading progress
```

This is enough to validate whether the application is personally useful before building adaptation, RAG, STT, or sophisticated spaced repetition.

# Architecture guardrails

Avoid introducing a technology until a concrete requirement justifies it.

Good early choices:

- modular ASP.NET Core application
- PostgreSQL
- EF Core
- Angular
- background processing only for operations that are actually long-running
- provider interfaces around AI / TTS integrations
- Testcontainers for integration testing
- Docker Compose for local dependencies

Probably unnecessary at the beginning:

- Kubernetes
- Kafka
- event sourcing
- generic workflow engine
- separate vector database
- multiple microservices
- elaborate CQRS infrastructure
- multiple LLM providers before one workflow is proven

# Portfolio checkpoints

The repository becomes portfolio-worthy before the full roadmap is complete.

## Checkpoint A

Reader MVP + clean README + Docker + tests + CI.

Signal: full-stack product engineering.

## Checkpoint B

Adaptive text + vocabulary-aware processing + evaluation examples.

Signal: applied AI with product value.

## Checkpoint C

Background jobs + caching + observability + richer integration tests.

Signal: production-minded engineering.

## Checkpoint D

Pronunciation / STT or semantic retrieval, only after the core loop is solid.

Signal: broader AI / speech / retrieval competence without turning the project into a technology showcase.
