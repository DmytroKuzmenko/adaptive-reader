# Adaptive Reader Roadmap

This roadmap is intentionally conservative. The goal is to reach a useful product quickly and keep advanced AI ideas from blocking the first working version.

The **MVP** (previously "Phase 0: foundation" and "Phase 1: useful reader MVP") is specified in [MVP_SPEC.md](MVP_SPEC.md) and built according to [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md). Those two documents are the source of truth for the first release; this file describes what comes after it.

## Phase 1: reader MVP

See [MVP_SPEC.md](MVP_SPEC.md).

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

# Architecture guardrails

Avoid introducing a technology until a concrete requirement justifies it. The v1 architecture and the list of things deliberately not built are in [ARCHITECTURE.md](ARCHITECTURE.md); the reasoning is in [DECISIONS.md](DECISIONS.md).

# Portfolio checkpoints

The repository becomes portfolio-worthy before the full roadmap is complete.

## Checkpoint A

Reader MVP + clean README + Docker + tests + CI. Reached at the end of [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md).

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
