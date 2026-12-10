# Adaptive Reader Roadmap

This roadmap is intentionally conservative. The goal is to reach a useful product quickly and keep advanced AI ideas from blocking the first working version.

The **MVP** (previously "Phase 0: foundation" and "Phase 1: useful reader MVP") is specified in [MVP_SPEC.md](MVP_SPEC.md) and built according to [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md). Those two documents are the source of truth for the first release; this file describes what comes after it.

## Phase 1: reader MVP

See [MVP_SPEC.md](MVP_SPEC.md).

Success criterion:

> The application is already useful for reading German or English texts, looking up difficult passages, hearing pronunciation, and collecting vocabulary.

The MVP now also includes EPUB import, streamed explanations, AI cost reporting, and an evaluation report for explanations (re-plan of 2026-12-10, see [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md)).

---

## Usefulness filter for everything after the MVP

Every phase below is a set of **candidates**, not commitments. Before a candidate becomes a slice in the implementation plan, it must pass one question, answered in writing in the slice:

> Will the author use this at least once a week while reading real books?

- Ask it only after at least a month of real reading with the MVP, using the stored data (explanation counts per kind, saved items, reading progress) as evidence.
- If the answer is no, the feature is not built here, however good it would look in a portfolio. It goes to a list of ideas for a small, separate demonstration repository, to be considered only if a concrete gap against target job requirements remains.
- A technology is never a reason on its own. The architectural constraints (no background workers, no vector store, synchronous processing; D9 and ARCHITECTURE §14) stay as they are until a candidate that passed the filter actually needs a change, which is then recorded as a new decision.

Current candidates, phrased as reading problems rather than technologies:

| Candidate | Reading problem it solves | Phase | Likely technical consequence |
|---|---|---|---|
| Adapted chapter | A chapter is slightly above my level; I want an easier version next to the original | 2 | long-running generation → revisit D9; meaning-preservation evaluations |
| "Who is this again?" | On page 200 I forgot a character or an earlier event; answer only from what I have already read, with links to the passages (spoiler-free) | 5 | full-text search first; embeddings only if evaluations show they help |
| "Where did I see this word?" | Show earlier sentences with this word across my books | 5 | PostgreSQL full-text search |
| Review texts from my vocabulary | Practise saved words in a short new text | 3 | generation constrained by the vocabulary list |
| Vocabulary in my assistant | Quiz me on this week's words from a general AI assistant | – | an MCP server over the vocabulary API |
| Speaking practice | Repeat a sentence and hear what I got wrong | 4 | STT |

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

Reader MVP + clean README + Docker + tests + CI + streamed structured explanations + AI cost reporting + evaluation report + public read-only demo. A first version is reached after Slice 9 and the complete one at the end of [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md).

Signal: full-stack product engineering with production-minded AI integration.

## Checkpoint B

Adaptive text + vocabulary-aware processing + evaluation examples.

Signal: applied AI with product value.

## Checkpoint C

Background jobs + caching + observability + richer integration tests.

Signal: production-minded engineering.

## Checkpoint D

Pronunciation / STT or semantic retrieval, only after the core loop is solid.

Signal: broader AI / speech / retrieval competence without turning the project into a technology showcase.
