# Adaptive Reader: Project Vision

> This is the long-term vision and idea collection. It is not the specification of what is being built now.
> The current release scope is [MVP_SPEC.md](MVP_SPEC.md); the chosen architecture and domain model are in [ARCHITECTURE.md](ARCHITECTURE.md);
> the reasons behind the choices are in [DECISIONS.md](DECISIONS.md). Where this document and those disagree, those win for implementation.

## 1. Problem

Language learners often use separate tools for reading, dictionaries, pronunciation, vocabulary review, flashcards, and AI explanations. These tools usually do not share a model of what the learner already knows.

Adaptive Reader should combine those activities around one central idea:

> Reading material should adapt to the learner, and the learner model should improve through reading.

The application should be useful for real German and English study, especially for learners who already read authentic material but still need support with vocabulary, difficult sentences, pronunciation, and active review.

---

## 2. Target use cases

### Read authentic material

A learner imports or pastes a text and reads it normally.

For any word, phrase, or sentence they can request:

- contextual meaning
- translation
- grammar explanation
- pronunciation
- example sentences
- a simpler explanation in the target language

The key point is context. The system should explain what a word means **here**, not only return a dictionary definition.

### Adapt text to the learner's level

A difficult passage can be rewritten to a selected CEFR level such as B1 or B2.

Example flow:

```text
Original C1/C2 passage
        ↓
Target level: B1/B2
        ↓
Meaning-preserving adaptation
        ↓
Original | Simplified | Side-by-side
```

The adapted version should preserve the important meaning while reducing unnecessary lexical and grammatical difficulty.

### Learn from a personal vocabulary model

The application tracks words and phrases as, for example:

- known
- learning
- new / unknown
- due for review

This allows the reader to estimate which parts of a text are likely to be difficult for this specific learner.

A simple future profile might look like:

```text
Known German words: 4,230
Learning: 318
Due for review today: 27
New this week: 42
```

These numbers must always be based on actual application data rather than inferred or fabricated metrics.

### Reuse vocabulary that needs review

A particularly important product idea is to connect text adaptation and spaced repetition.

When adapting or generating learning material, the system can receive:

```text
Target level: B2
Known vocabulary: ...
Words due for review:
- erreichen
- berücksichtigen
- scheitern
- Voraussetzung
- überzeugen
```

The generated or adapted text should then prefer known vocabulary and naturally reuse selected review words when this can be done without distorting the source meaning.

This turns review from an isolated flashcard activity into contextual reading practice.

---

## 3. Reading experience

The reading UI should eventually support:

- document / book library
- chapters
- reading progress
- sentence-level interaction
- word and phrase selection
- original / adapted / side-by-side modes
- highlighting by vocabulary status
- pronunciation button
- quick "add to learning" action
- quick explanation without leaving the text
- mobile-first layout

The first version should avoid trying to become a complete EPUB ecosystem. Plain text, Markdown, HTML extraction, or another narrow input format is enough until the learning loop is proven useful.

---

## 4. Vocabulary model

A useful vocabulary system should distinguish between the lexical item and an encounter in a specific text.

Possible concepts:

```text
Lexeme
- language
- lemma
- part of speech

UserWordState
- status
- familiarity
- firstSeenAt
- lastSeenAt
- nextReviewAt

WordEncounter
- document
- sentence
- surface form
- context
- timestamp
```

This allows questions such as:

- Have I seen this word before?
- In which texts did I see it?
- Is this word actually known or only familiar?
- Which learning words occur in the current chapter?
- Which words should I review today?

The exact model can evolve. It should not become a linguistic research project in the MVP.

---

## 5. Pronunciation and listening

### TTS

The first audio feature should be text-to-speech for:

- selected words
- phrases
- sentences

Useful controls:

- normal / slower playback
- repeat
- sentence loop
- optional shadowing mode

Generated audio can be cached by normalized text, language, voice, and speed where provider terms permit it.

### STT and pronunciation practice

A later version can let the learner read a sentence aloud:

```text
Target sentence
      ↓
Microphone recording
      ↓
Speech-to-text / alignment
      ↓
Comparison
      ↓
Focused feedback
```

The system should avoid pretending that a general STT confidence score is a complete pronunciation assessment. Feedback should be explicit about what is actually measured.

---

## 6. AI features that genuinely add value

### Contextual explanation

Given a selected span and its sentence / paragraph context, explain:

- meaning in this context
- grammar where useful
- simpler target-language explanation
- translation only when requested or useful

### CEFR-aware adaptation

Adapt a passage to a target difficulty while preserving meaning.

Potential quality checks:

- key facts preserved
- names and numbers preserved
- no invented facts
- target vocabulary complexity reduced
- grammar complexity reduced where necessary

### Vocabulary-aware adaptation

Prefer vocabulary the user already knows and intentionally reuse learning words when appropriate.

### Review content generation

Generate short exercises, mini-stories, or example sentences using words currently due for review.

This should remain grounded in the learner's actual vocabulary list rather than becoming a generic content generator.

### Search over reading history

Future examples:

- "Where have I seen Voraussetzung before?"
- "Show me sentences containing scheitern."
- "Find earlier texts related to this topic."

This can begin as conventional relational / full-text search. Embeddings and hybrid retrieval should only be added when semantic retrieval provides measurable benefit.

### RAG over personal learning material

A later RAG feature could answer questions across imported texts, vocabulary notes, and previous explanations while citing the source passages.

This is intentionally a later capability. A generic "chat with documents" interface is not the core product.

---

## 7. Possible processing pipeline

A document-processing pipeline could evolve toward:

```text
Import
  ↓
Normalize text
  ↓
Detect language
  ↓
Segment chapters / paragraphs / sentences
  ↓
Token / lemma analysis
  ↓
Compare against user vocabulary
  ↓
Estimate difficulty
  ↓
Optional AI adaptation / explanation
  ↓
Cache derived results
```

Long-running processing should happen asynchronously once document size or AI latency makes synchronous requests uncomfortable.

---

## 8. Possible backend model

Initial entities might include:

```text
User
LanguageProfile
Document
Chapter
Paragraph / Sentence
Lexeme
UserWordState
WordEncounter
ReadingSession
ReviewItem
GeneratedExplanation
AdaptedPassage
AudioAsset
```

Not all of these need to exist in the first release.

A senior implementation should prefer a small coherent model over creating an entity for every future idea.

---

## 9. Architecture direction

A pragmatic starting point:

```text
Angular application
        ↓
ASP.NET Core API
        ↓
Application / domain modules
        ↓
PostgreSQL

        + background worker
        + AI provider adapter
        + TTS provider adapter
```

Initially this can be one deployable backend plus a worker hosted in the same solution or process where appropriate.

A microservice split is not a project goal.

Potential modules:

- Library / Documents
- Reading
- Vocabulary
- Review
- AI Adaptation
- Speech

The boundaries should follow real responsibilities, not a desire to demonstrate architectural patterns.

---

## 10. Engineering topics worth demonstrating

Because this is also a portfolio project, some technical concerns are especially useful when they arise naturally:

### Background processing

Document processing, embeddings, TTS generation, or expensive AI adaptation should be restartable and observable.

### Idempotency

Repeated import or repeated AI-processing requests should not create uncontrolled duplicate derived data.

### Caching

Potential cache keys:

```text
hash(text + language + targetLevel + learnerProfileVersion + promptVersion)
```

The exact key needs careful design because learner vocabulary changes over time.

### Versioning AI-derived output

Store enough metadata to know which model / prompt / learner profile produced an adapted passage. This makes regeneration and debugging possible.

### Evaluation

AI quality should be tested rather than described with vague claims.

Possible evaluation dimensions:

- factual preservation after adaptation
- vocabulary difficulty before / after
- percentage of requested review words used naturally
- retrieval precision for "where have I seen this word?"
- response latency and cost

### Observability

Once asynchronous AI jobs exist, useful metrics might include:

- document processing duration
- AI request latency
- failed / retried jobs
- adaptation cache hit rate
- TTS generation time
- review queue size

OpenTelemetry should be added when there is something meaningful to observe, not only to add a logo to the README.

---

## 11. Product ideas for later exploration

These ideas are intentionally outside the initial MVP but worth preserving.

### Known-vocabulary constrained reading

Generate or adapt content so that, for example, 95% of running words come from known vocabulary while the remaining 5% contain controlled learning material.

### Progressive adaptation

Instead of one "simplified" version, offer:

```text
Original
B2
B1
A2
```

This could be useful for comparing how grammar and vocabulary change with level.

### Assisted extensive reading

Keep interruptions low. The learner can define how much support they want:

- minimal: translation on click
- assisted: unknown words highlighted
- learning: explanations and review suggestions

### Reading-to-review loop

After a session:

```text
You read 1,850 words
12 learning words encountered
5 new words saved
8 words are now due for review
```

### Review-to-reading loop

When enough words are due, generate a short text that naturally includes them.

### Personal difficulty score

Difficulty should eventually depend on the learner, not only on CEFR labels.

A B2 text containing mostly familiar vocabulary may be easier for one learner than a B1 text in an unfamiliar domain.

### Topic-aware learning

The user could deliberately build vocabulary for a domain such as:

- software engineering interviews
- workplace German
- news
- travel

The reader could prioritize relevant texts and vocabulary.

---

## 12. Non-goals for the first versions

To keep the project deliverable, do not initially build:

- a complete Kindle / EPUB replacement
- a social network
- a marketplace for books
- a generic AI agent platform
- multi-agent orchestration
- model training or fine-tuning
- a full linguistic parser
- native mobile apps before the web experience proves useful
- dozens of AI providers
- microservices without a deployment reason

---

## 13. Privacy and copyright considerations

The application should be designed so that imported copyrighted text is treated as user-provided learning material and is not redistributed through the repository.

Repository examples and tests should use:

- public-domain text
- appropriately licensed material
- short synthetic examples

Secrets and API keys must never be committed.

If external AI or speech providers receive user text, the product should make that boundary explicit.

---

## 14. Portfolio story

Adaptive Reader should demonstrate a different competency from a pure backend reliability project.

The intended signal is:

> I can build a real full-stack product, model a non-trivial learning domain, integrate AI and speech capabilities where they provide concrete value, and keep deterministic product state separate from probabilistic AI output.

The strongest version of the project is not the one with the largest number of AI features. It is the one where the reading → learning → review loop is genuinely useful.
