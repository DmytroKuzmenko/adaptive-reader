# Adaptive Reader

Adaptive Reader is a personal language-learning reader for German and English.

The goal is to turn normal reading into an adaptive learning process: the application should understand the learner's current vocabulary, help with pronunciation and comprehension, simplify difficult passages when needed, and deliberately reuse words that are due for review.

> Status: early product concept. The repository currently contains product and architecture notes rather than a finished implementation.

## Core idea

A traditional reader shows text. Adaptive Reader should also answer questions such as:

- Which words in this chapter are probably new for me?
- What does this word mean in this specific sentence?
- How is this word or sentence pronounced?
- Can this paragraph be rewritten at B1/B2 level without losing the meaning?
- Can I compare the original and adapted versions side by side?
- Have I seen this word before?
- Which words are currently due for review?
- Can the next adapted text naturally reuse vocabulary I am learning?

The product is intended to be useful as a real everyday tool, not only as an AI demonstration.

## Initial product scope

The first useful version should focus on four areas:

1. **Reading**
   - import or paste text
   - chapters / documents
   - sentence-level navigation
   - mobile-friendly reading interface

2. **Vocabulary**
   - mark a word or phrase as known, learning, or new
   - save meaning in context
   - track encounters across texts
   - maintain a review queue

3. **Adaptive explanations and text**
   - explain a selected word or sentence in context
   - simplify a difficult passage to a target CEFR level
   - show original and adapted text side by side
   - prefer known vocabulary when generating adapted text
   - optionally reuse words that the learner needs to review

4. **Pronunciation**
   - text-to-speech for words, phrases, and sentences
   - playback speed controls
   - repeat / shadowing mode

## Possible later capabilities

- spaced repetition scheduling
- personal vocabulary model
- CEFR-aware difficulty estimation
- speech-to-text pronunciation practice
- alignment between spoken and target text
- feedback on pronunciation
- semantic search across previously read texts
- "where have I seen this word before?"
- generation of short stories using vocabulary due for review
- hybrid search and RAG over the learner's own reading history
- statistics about reading time, vocabulary growth, and review performance

## Technology direction

The current likely stack is:

- ASP.NET Core
- Angular / TypeScript
- PostgreSQL
- EF Core
- background workers for document processing and AI tasks
- LLM APIs or local models where useful
- TTS and later STT
- Docker for local development
- automated unit and integration tests
- OpenTelemetry / structured logging when the backend grows enough to justify it

The exact architecture is intentionally not fixed yet. The project should prefer the simplest design that supports the current product requirements and avoid unnecessary microservices.

## Design principle

AI should support the learning workflow rather than become the product by itself.

For example, a useful pipeline is:

```text
Text
  -> sentence segmentation
  -> vocabulary analysis
  -> difficulty estimation
  -> adaptation / explanation
  -> validation
  -> cache
```

The application should keep deterministic data such as vocabulary state, review scheduling, reading progress, and user history separate from probabilistic AI output.

## Documentation

- [Project vision and feature ideas](docs/PROJECT_VISION.md)
- [Initial roadmap](docs/ROADMAP.md)

## Portfolio intent

Adaptive Reader is also intended to demonstrate modern full-stack engineering in a real product context: ASP.NET Core, Angular, domain modelling, background processing, AI integration, caching, testing, observability, and pragmatic architectural trade-offs.
