# Adaptive Reader: MVP Specification

This document is the source of truth for **what the first usable release does**.
It narrows the long-term concept in [PROJECT_VISION.md](PROJECT_VISION.md) to something one person can use every day for reading German and English.

- Architecture: [ARCHITECTURE.md](ARCHITECTURE.md)
- Decisions and trade-offs: [DECISIONS.md](DECISIONS.md)
- Build order: [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md)
- Later phases: [ROADMAP.md](ROADMAP.md)

Anything not listed under *Scope* is out of scope for the MVP, even if the vision mentions it.

---

## 1. Goal

> Read a German or English text on a phone or laptop, understand difficult words and sentences without leaving the text, hear how they are pronounced, and keep the vocabulary I decided to learn together with the sentence where I met it.

The MVP is a **reader with a vocabulary memory**. It is deliberately not yet adaptive. It creates the deterministic data (documents, sentences, encounters, vocabulary state) that every later adaptive feature depends on.

Success criterion: the author uses it for real reading for several weeks instead of a plain text reader plus a dictionary.

## 2. Scope

| Area | In the MVP |
|---|---|
| Library | paste text or upload an EPUB book, choose language and title, see a list of documents, open, rename, delete |
| Document structure | sections (chapters), paragraphs, sentences, produced deterministically at import |
| Reader | responsive reading view, section navigation, automatic save and restore of reading position |
| Selection | select a word, a phrase inside one sentence, or a whole sentence |
| Vocabulary | save a word or phrase as *Learning*, mark as *Known*, edit headword, delete; list, filter, search |
| Encounters | every save records the sentence and document where the item was met; visible from the vocabulary page and highlighted in the reader |
| Explanation | AI-generated contextual explanation of the selection (meaning here, translation, grammar note, suggested headword), streamed to the reader, stored with provider metadata, token usage, and estimated cost |
| AI quality and cost | per-month AI usage (calls, cache hits, tokens, estimated cost, latency); a reproducible evaluation report for explanations |
| Pronunciation | text-to-speech for a word, phrase, or sentence, cached, with normal and slow playback |
| Account | single personal login with one configured password; every record is owned by a user id |

## 3. Non-goals

These are explicitly **not** part of the MVP. Most return in later phases of the roadmap.

- Text simplification / adaptation to a CEFR level, side-by-side view, vocabulary-aware rewriting (Phase 2)
- Highlighting of *unknown* words by scanning the whole text against the vocabulary (Phase 2)
- Review queue, spaced repetition, familiarity scores, statistics (Phase 3)
- STT, pronunciation feedback, shadowing mode, sentence loops (Phase 4)
- Full-text or semantic search over reading history, RAG (Phase 5)
- Lemmatisation or part-of-speech tagging by a linguistic parser
- PDF or URL import, `.txt` upload; text arrives by paste or as an EPUB file
- Editing document text after import
- Registration, multiple accounts, sharing, roles
- Offline mode, PWA, native apps
- Background jobs, queues, caching layers beyond the database
- More than one active AI or TTS backend at a time, prompt management UI, provider switching at runtime (the chat backend is chosen by configuration at startup; see D15)
- Using an evaluation harness at runtime; evaluations are an offline developer tool (D17)

## 4. Key terminology

| Term | Meaning in this project |
|---|---|
| **Target language** | The language of the text being read: `de` or `en`. |
| **Explanation language** | The language explanations and translations are written in. One setting per user (default `en`). |
| **Document** | One imported text with a title and a target language. Immutable after import except for its title. |
| **Section** | An ordered chapter-like part of a document. Every document has at least one section. |
| **Paragraph** | A run of sentences separated from others by a blank line. Stored as an index on sentences, not as an entity. |
| **Sentence** | The smallest addressable text unit. Anchor for reading position, encounters, explanations, and TTS. Produced by a rule-based splitter that is allowed to be imperfect. |
| **Selection** | A word, a phrase (several consecutive words in one sentence), or a whole sentence chosen by the user. |
| **Surface form** | The exact text as selected in the sentence, for example `ging`. |
| **Headword** | The form under which a vocabulary item is stored, for example `gehen`. Defaults to the surface form; the user may edit it; the explanation may suggest one. |
| **Vocabulary item** | A headword in one target language owned by one user, with a status. A phrase is a vocabulary item whose headword contains spaces. |
| **Status** | `Learning` (default when saved) or `Known`. A word that is not in the vocabulary is implicitly *new/unknown*. |
| **Encounter** | The fact that a vocabulary item was saved from a specific sentence, with a snapshot of that sentence and an optional note about its meaning there. |
| **Explanation** | AI-generated, structured output about a selection in its sentence context, stored together with provider, model, and prompt version. Never authoritative. |
| **Audio clip** | Cached TTS output for one exact text, language, voice, and provider. |

## 5. User workflows

### W1. Import a text

1. User opens *Library* and chooses *Add text*.
2. User pastes text, chooses the target language (`de` / `en`), optionally edits the title (prefilled from the first non-empty line, truncated to 120 characters).
3. On save the text is split into sections, paragraphs, and sentences.
4. The new document opens in the reader at the first sentence.

### W2. Read and continue

1. Library lists documents, most recently read first, with a progress percentage.
2. Opening a document restores the last reading position (section and sentence) and scrolls there.
3. While scrolling, the position is saved automatically.
4. Sections can be navigated with previous / next and a table of contents.

### W3. Understand a selection

1. In the reader the user taps a word, drags to select a phrase inside one sentence, or uses the sentence action to select the whole sentence.
2. An action sheet shows the selection and the buttons *Explain*, *Listen*, *Save to Learning* (the last only for words and phrases).
3. *Explain* shows a structured explanation. A second request for the same selection in the same sentence returns the stored explanation without calling the provider.
4. *Listen* plays the selection. A second click uses the cached audio.

### W4. Save vocabulary

1. From the action sheet the user chooses *Save to Learning*.
2. The headword is prefilled with the surface form, or with the headword suggested by the explanation if one was already generated. The meaning note is prefilled from the explanation's meaning-in-context if available. Both are editable.
3. Saving creates the vocabulary item if it does not exist for this language and records an encounter for this sentence.
4. The saved surface form is marked in the reader for this sentence.

### W5. Review saved vocabulary

1. *Vocabulary* page lists items, newest first, filterable by language and status, searchable by headword substring.
2. Each item shows its headword, status, number of encounters, and the note of its latest encounter.
3. The item detail shows all encounters with the sentence text, document title, and a link that opens the reader at that sentence if the document still exists.
4. The user can change status, edit the headword, edit an encounter note, delete an encounter, or delete the item.

### W6. Sign in

1. Opening the app without a valid session shows a login page with a single password field.
2. A correct password creates a long-lived session cookie. There is no registration and no password reset in the app; the password is configuration.

## 6. User stories and acceptance criteria

Criteria are written so that another coding agent can implement them without inventing behaviour. Numbers are product decisions unless marked as *validate*.

### 6.1 Library and import

**S1. As a reader, I can add a text by pasting it.**

- `POST /api/documents` accepts `language` (`de` | `en`), optional `title`, and `text`.
- Text is normalised before anything else: BOM removed, `\r\n` and `\r` become `\n`, tabs and non-breaking spaces become regular spaces, trailing whitespace on lines removed. Implementation details: the BOM (U+FEFF) is removed wherever it occurs; "non-breaking spaces" are U+00A0 and U+202F; leading and trailing blank lines of the whole text are removed (so that a trailing newline does not defeat duplicate detection); indentation and spacing inside lines are kept.
- Rejected with 400 and an error code when: text is empty after normalisation; text exceeds 1,000,000 characters (measured on the text as sent, before normalisation); language is not `de` or `en`; title exceeds 200 characters.
- If the user already has a document with the same target language and identical normalised text, the request is rejected with 409 and the existing document id. Titles do not matter for this check.
- Title default: the first non-empty line, with leading `#` characters removed, trimmed to 120 characters (`Untitled` if nothing is left). If the user provides a title it is used unchanged (trimmed).
- Word count is computed at import as the number of whitespace-separated tokens containing at least one letter or digit, and stored.
- Response: 201 with the document id, title, language, section count, and word count.

**S1a. As a reader, I can add a book by uploading an EPUB file.**

- `POST /api/documents/epub` accepts multipart form data: `file` (required), optional `language` (`de` | `en`), optional `title`. The request must carry an `X-Requested-With` header (any value); without it the API answers 400 `csrf_header_missing` (see ARCHITECTURE §8).
- Size: a file over 20 MB is rejected with 400 `file_too_large`; a request body over 25 MB is cut off by the server with 413 `file_too_large`.
- Language: an explicit `language` wins. Without it the book's `dc:language` is used when its primary subtag is `de` or `en`; otherwise 400 `invalid_language`, and the UI asks the user to choose.
- The EPUB is converted to *canonical import text* and then imported exactly as a pasted text (S1–S3), so normalisation, the 1,000,000-character limit, section and sentence splitting, word count, and duplicate detection are identical. A book uploaded twice, or uploaded after the same text was pasted, gives 409 with the existing document id.
- Conversion rules:
  - Content documents are read in spine order; non-linear spine items, images, scripts, styles, SVG, and MathML are ignored.
  - Section boundaries come from the table of contents (the EPUB 3 nav document's `toc` nav, otherwise the EPUB 2 NCX `navMap`; the NCX `pageList` is ignored). An entry without a fragment starts a section at the beginning of its document; an entry with a fragment starts a section at the element with that `id`, so a book that keeps all chapters in one file still gets one section per chapter. The first entry per target wins. Each boundary is emitted as a `# <entry label>` line, so S2 creates the section.
  - A document that the table of contents does not mention at all takes its first `h1`–`h3` as the title. A document targeted only by fragments has no title at its start, and its text before the first targeted element continues the previous section (or the document-title section).
  - A heading that repeats its section title (case-insensitive, whitespace-collapsed, `br` read as a space) is not repeated as a paragraph; a heading that differs is kept as a paragraph.
  - A title with no paragraph before the next title (cover page, image-only chapter, a part title directly followed by its first chapter) is dropped.
  - Block elements (`p`, `div`, `h1`–`h6`, `li`, `blockquote`, table cells, and similar) become paragraphs separated by a blank line; `br` becomes a line break inside the paragraph; inline markup is dropped and its text kept; HTML whitespace collapses; footnote reference links (`epub:type="noteref"`) are removed; soft hyphens and zero-width characters are removed.
- Title default: the EPUB metadata title (`dc:title`), whitespace-collapsed and cut to 120 characters; a user-supplied title wins.
- Rejected with 400 `epub_invalid` when the file is missing or not a readable EPUB (not a zip, no container or package document, no spine with text documents, a content document listed as encrypted in `META-INF/encryption.xml`, i.e. DRM; obfuscated fonts alone are fine, an entry that inflates beyond 32 MB), and with the S1 errors when the converted text violates them (for example `empty_text` for a book of images only).
- The uploaded file is not stored; only the resulting document is.
- Known limitation: section titles are the table-of-contents labels as the publisher wrote them. Some Project Gutenberg editions include illustration captions in those labels (for example `He rode a black horse. CHAPTER III.`); the boundaries are still right.
- Response: as S1.

**S2. Section splitting is deterministic and predictable.**

- A section boundary is a line that either starts with one to three `#` followed by a space, or matches, case-insensitively and alone on its line, `^(chapter|kapitel|teil|part)\s+([0-9]+|[ivxlc]+)\b.{0,60}$` or the German ordinal form `^\p{L}+(tes|ter)\s+(kapitel|teil|buch)$` (`Erstes Kapitel`, `Zweiter Teil`; added in Slice 6 because older German books, including Project Gutenberg editions, mark chapters this way).
- The boundary line becomes the section title (with the `#` prefix removed). Text before the first boundary becomes a section titled with the document title. A document without boundaries has exactly one section titled with the document title.
- Sections are ordered by position and expose a zero-based `order`.
- Empty sections (a heading immediately followed by another heading) are dropped.

**S3. Paragraphs and sentences are produced by a rule-based splitter.**

- Paragraphs are separated by one or more blank lines. Single line breaks inside a paragraph are treated as spaces.
- Sentence boundaries: a `.`, `!`, `?`, or `…` (a run of these counts as one terminator; optionally followed by closing quotes or brackets) followed by whitespace and then an uppercase letter, an opening quote, or a digit. The closing characters are `"` `”` `“` `’` `‘` `'` `«` `)` `]` (`“` and `«` are the German closing quotes); the opening quotes are `"` `“` `„` `‘` `‚` `'` `»` `«`. Brackets do not open a sentence. The abbreviation, number, and initial rules below apply only to a single `.`, so `...` is a normal terminator.
- Not a boundary: a period that ends a token in the abbreviation list for the language (German: `z. B.`, `bzw.`, `usw.`, `Dr.`, `Nr.`, `ca.`, `evtl.`, `Hr.`, `Fr.`; English: `Mr.`, `Mrs.`, `Ms.`, `Dr.`, `e.g.`, `i.e.`, `etc.`, `vs.`), a period inside a number (`3.5`), a period after a single uppercase letter (`J. Smith`), or a period immediately after a token of one to four digits (`am 3. Oktober`, `Kapitel 2. Teil`). The last rule means a sentence that ends with a bare number is merged with the following sentence; that is an accepted cost of not having a linguistic parser.
- A sentence never spans paragraphs. Each sentence stores `paragraphIndex` (zero-based within the section) and `order` (zero-based within the section).
- Segmentation errors are acceptable in the MVP. They must never lose or duplicate characters. Losslessness is defined against the *canonical paragraph text*: the paragraph after S1 normalisation, with every line break and run of whitespace replaced by a single space and leading/trailing whitespace removed. Splitting only cuts this string at whitespace positions and trims the pieces; therefore joining the paragraph's sentences with single spaces must reproduce the canonical paragraph text exactly. Tests assert this property.
- The splitter is a pure function with unit tests covering the rules above for both languages.

**S4. As a reader, I can see my documents.**

- `GET /api/documents` returns the current user's documents ordered by *last activity* descending, where last activity is `ReadingProgress.UpdatedAt` when progress exists and `createdAt` otherwise.
- Each entry has id, title, language, word count, section count, `createdAt`, and progress as `{ percent, updatedAt }` (percent is a 0–100 integer, see S8) or `null` when the document has never been read.
- `GET /api/documents/{id}` returns the document header, its sections (id, order, title, sentence count), and the current progress. It is a pure read: no `GET` endpoint changes stored state.
- `GET /api/documents/{id}/sections/{sectionId}` returns the section with its sentences (id, order, paragraphIndex, text), the ids of the previous and next section, and the encounters recorded in this section (sentence id, surface form, vocabulary item id).
- Documents of another user return 404, never 403.

**S5. As a reader, I can rename and delete a document.**

- `PATCH /api/documents/{id}` accepts a new title (1–200 characters).
- `DELETE /api/documents/{id}` removes the document, its sections, sentences, reading progress, and explanations linked to its sentences. Encounters survive: their `sentenceId` becomes null and their snapshot of sentence text and document title remains visible.
- The reader asks for confirmation before deleting.

### 6.2 Reader and progress

**S6. As a reader, I can read a section comfortably on a phone.**

- Reader route: `/read/{documentId}/{sectionId}`; opening `/read/{documentId}` redirects to the section of the saved position or the first section.
- Sentences are rendered inline inside paragraphs; a paragraph is a block element; sentence boundaries are not visually marked except when a sentence is selected.
- The layout works from 360 px width upward: no horizontal scrolling, readable line length, a fixed top bar with the document title and section navigation.
- Font size can be changed in three steps and is remembered in the browser (local storage only).

**S7. As a reader, I can move between sections.**

- Previous / next buttons and a table-of-contents list with section titles. Navigating to a section scrolls to its first sentence unless it is the section of the saved position, in which case it scrolls to the saved sentence.

**S8. My reading position is saved and restored automatically.**

- Position = the first sentence whose top edge is inside the viewport, evaluated on scroll.
- The client sends `PUT /api/documents/{id}/progress` with `sectionId` and `sentenceId` at most once every 2 seconds while the position changes, and immediately when the page is hidden or the user navigates away.
- The server validates that the sentence belongs to the section and the section to the document, otherwise 400. Last write wins.
- `percent` = floor(100 × (number of sentences in all earlier sections + order of the sentence + 1) / total sentence count). A document whose last sentence has been reached shows 100.
- Reopening the document scrolls to the saved sentence. If the saved sentence no longer exists (cannot happen while documents are immutable, but guard anyway) the first sentence is used.
- When the reader opens a section, the client immediately sends one `PUT …/progress` for the position it shows (the saved sentence or the first sentence), so opening a document counts as reading activity and moves it to the top of the library.
- The library shows the percentage and *Continue* opens the saved position.

### 6.3 Selection

**S9. As a reader, I can select a word, a phrase, or a sentence.**

- Word: a single tap on a token selects it. Tokens are produced client-side with a Unicode-aware pattern: a maximal run of letters, marks, digits, apostrophes (`'` `’`), and hyphens that starts with a letter or digit. Punctuation outside the token is never part of the selection.
- Phrase: a native text selection whose start and end lie in the same sentence. The selection is expanded to whole tokens and trimmed of surrounding punctuation and whitespace. A selection spanning two sentences is reduced to the part inside the sentence where it started; if that is empty the selection is ignored.
- Sentence: a long press on a sentence, or a *Sentence* button in the action sheet after a word selection, selects the whole sentence. As built (Slice 8) only the *Sentence* button exists: on phones a long press already starts the native text selection that phrase selection relies on, so a second meaning for the same gesture is left to *validate through usage*. With explanations available, *Sentence* also starts the explanation of the sentence; a sentence cannot be saved.
- Selecting shows an action sheet with the selected text, *Explain*, *Listen*, and (words and phrases only) *Save to Learning*. If the selection equals a surface form already saved from this sentence, the button reads *Saved* and opens the vocabulary item instead. *Explain* and *Listen* appear with their slices (8 and 11); from Slice 10 *Saved* opens the vocabulary item.
- A native selection opens the action sheet once it has been unchanged for 400 ms, so the sheet does not jump while selection handles are being dragged. Saving opens a dialog with the headword (prefilled with the selection, editable) and an optional note.
- The selected sentence is visually highlighted while the action sheet is open.
- *Validate through usage:* the exact touch gestures. The requirement is that word tap, in-sentence phrase selection, and sentence selection are each reachable on iOS Safari and Android Chrome.

### 6.4 Vocabulary and encounters

**S10. As a learner, I can save a word or phrase with its context.**

- `POST /api/vocabulary` accepts `language`, `headword`, `surfaceForm`, `sentenceId`, and optional `note`.
- Validation (400 with an error code): surface form must occur in the sentence text (ordinal, case-sensitive substring) — `surface_form_not_in_sentence`; headword 1–100 characters after trimming and whitespace collapsing and containing at least one letter — `invalid_headword`; surface form 1–100 characters — `invalid_surface_form`; note at most 1,000 characters — `note_too_long`; `language` must equal the document's language — `language_mismatch`. A sentence that does not exist or belongs to another user is 404 `sentence_not_found`.
- Headword normalisation for identity: trim, collapse internal whitespace to single spaces, lowercase with invariant culture. The original casing is kept for display (`Haus`, not `haus`).
- If no item with this normalised headword exists for the user and language, one is created with status `Learning`. If it exists, it is reused and its status is unchanged.
- An encounter is created for (item, sentence) with the surface form, the sentence text, the document title, and the note. If an encounter for the same item and sentence already exists, it is updated with the new note if a note was sent, and no duplicate is created.
- Response: 200 or 201 with the item (id, headword, status, encounter count) and the encounter id, plus `created: true|false` for the item.

**S11. As a learner, I can browse and manage my vocabulary.**

- `GET /api/vocabulary?language=&status=&search=&page=&pageSize=` returns items ordered by `createdAt` descending, page size default 50, maximum 200. `search` is a case-insensitive substring match on the normalised headword. Each item includes headword, language, status, encounter count, `createdAt`, and the latest encounter's note and sentence text. The response is `{ items, page, pageSize, total }`; `page` is 1-based, and a page beyond the end is empty. Errors: `invalid_paging` (page below 1, page size outside 1–200), `invalid_language`, `invalid_status`.
- `GET /api/vocabulary/{id}` returns the item and all encounters ordered by `createdAt` descending, each with surface form, sentence text, document title, note, `sentenceId` (nullable), `documentId` (nullable), and `sectionId` (nullable).
- `PATCH /api/vocabulary/{id}` accepts `status` (`Learning` | `Known`) and/or `headword`. Changing the headword to one that already exists for this language returns 409 `headword_taken` with the other item's `vocabularyItemId` (the UI links to it); there is no automatic merge in the MVP. A change of casing only is allowed. Unknown or foreign items and encounters are 404 `vocabulary_item_not_found` / `encounter_not_found`.
- `PATCH /api/vocabulary/{id}/encounters/{encounterId}` accepts `note` (0–1000 characters; empty clears it).
- `DELETE /api/vocabulary/{id}/encounters/{encounterId}` removes one encounter; deleting the last encounter does not delete the item.
- `DELETE /api/vocabulary/{id}` removes the item and all its encounters.
- *Open in reader* on an encounter goes to `/read/:documentId/:sectionId#<sentenceId>`: the reader scrolls that sentence to the centre, highlights it briefly, and reports it as the reading position (the link wins over the saved position). Encounters of a deleted document show *(document deleted)* and no link.
- The reader marks surface forms of encounters in the currently displayed section (from S4's section payload). Marking is limited to the exact sentence and surface form of the encounter (every occurrence of it within that sentence, case-sensitive); the MVP does not scan other sentences. A save made while the section is open is marked at once.

### 6.5 Explanations

**S12. As a learner, I can ask what a selection means here.**

- `POST /api/explanations` accepts `sentenceId`, `selectedText`, and `kind` (`word` | `phrase` | `sentence`). For `sentence`, `selectedText` must equal the sentence text.
- Validation: `selectedText` must occur in the sentence (case-sensitive) — `selection_not_in_sentence`; 1–100 characters for word and phrase — `invalid_selection`; for `sentence` it must equal the sentence text — `sentence_text_mismatch`; `kind` must be `word`, `phrase`, or `sentence` — `invalid_kind`; a sentence that does not exist or belongs to another user is 404 `sentence_not_found`. When explanations are unavailable (S15) both endpoints answer 503 `explanation_unavailable`.
- Context sent to the provider: the sentence, plus the previous and next sentence of the same section when they exist. Total context is capped at 2,000 characters: neighbours are dropped first (next before previous), then the sentence is truncated around the selection.
- The result is a structured object:

  | Field | Type | Meaning |
  |---|---|---|
  | `selectedText` | string | echo of the input |
  | `headword` | string \| null | suggested dictionary form (lemma) for words and phrases; null for sentences |
  | `partOfSpeech` | string \| null | short label such as `noun`, `verb`, `separable verb`, `idiom`; null for sentences |
  | `meaningInContext` | string | what it means in this sentence, in the explanation language |
  | `translation` | string | translation of the selection into the explanation language |
  | `targetLanguageExplanation` | string \| null | simple paraphrase in the target language |
  | `grammarNote` | string \| null | short note when grammar matters here (case, separable prefix, tense, word order) |

- Response also carries metadata: `provider`, `model`, `promptVersion`, `cached` (true when returned from storage), `createdAt`.
- Streaming: `POST /api/explanations/stream` accepts the same body and has the same validation, caching, `regenerate`, and storage rules, but answers with `text/event-stream`. Events: `field` (`{ name, value }`, emitted once per field as soon as that field is complete in the model output; partial field values are never emitted), `reset` (the adapter is starting its second attempt; the client discards fields shown so far), `done` (the complete validated result with metadata, identical to the non-streaming response body), and `error` (`{ code }`, for example `explanation_unavailable`). A cache hit emits only `done`. The row is stored before `done` is sent; nothing is stored when the stream ends in `error`. Fields shown during streaming are provisional; the `done` payload is what the panel finally displays and what *Save to Learning* uses. Validation errors (400) are returned as ordinary ProblemDetails before the stream starts. The non-streaming endpoint remains for clients and tests that do not need progress.
- Storage and reuse: an explanation belongs to the sentence it was requested for. It is stored with a cache key derived from the sentence id, kind, explanation language, prompt version, and the normalised selected text (target language and context are implied by the sentence). A later request with the same key returns the stored result without calling the provider. The same textual sentence in another imported document is a different sentence and gets its own explanation. Deleting a document deletes the explanations of its sentences. A `regenerate: true` flag bypasses the lookup, stores a new row, and becomes the newest result for that key.
- Failure behaviour: the provider adapter performs at most two attempts of the complete operation (request, response parsing, structured-output validation), retrying only transient HTTP/network failures (timeouts, HTTP 408/429/5xx) and invalid or unparsable structured output. Each attempt has a 30-second timeout. No other layer retries. After the second failed attempt the API returns 503 with error code `explanation_unavailable`, and nothing is stored. The UI shows the error inline with a *Retry* button.
- The explanation panel shows the fields in the order above, hides null fields, and offers *Save to Learning* prefilled with the suggested headword and meaning-in-context for words and phrases. It lives in the action sheet; it shows a `cached` badge, the model and prompt version, *Regenerate*, and on failure the message with *Retry*.
- Explanations are never used to change any stored state automatically. Only the user's explicit save copies values into the vocabulary.

### 6.6 Pronunciation

**S13. As a learner, I can hear a word, phrase, or sentence.**

- `POST /api/speech/clips` accepts `language` and `text` (1–500 characters, whitespace-collapsed). It returns the clip id and content type; the audio itself is fetched from `GET /api/speech/clips/{id}`, which streams the audio with long-lived immutable cache headers.
- A clip is identified by the hash of provider, voice, language, and normalised text, where normalisation is trim and whitespace collapsing only. Whitespace differences map to the same clip; casing differences produce different clips. A cache hit never calls the provider.
- The voice per language is server configuration, not a user setting, in the MVP.
- Playback speed is applied client-side (normal 1.0, slow 0.7). Only one clip per text is generated.
- The provider adapter performs at most two attempts of the complete operation (request and response handling), retrying only transient HTTP/network failures, with a 30-second timeout per attempt. No other layer retries. After the second failed attempt the API returns 503 with error code `speech_unavailable`.
- The *Listen* button shows a loading state while the clip is generated and is disabled when the server reports the feature as unavailable (see S15). As built: *Listen* sits in the action sheet for words, phrases, and sentences and is hidden when `features.speech` is false; *Normal* / *Slow* is remembered on the device. Errors: `invalid_text` (empty or over 500 characters after collapsing), `invalid_language`, `speech_unavailable` (503), `clip_not_found` (404). `POST` answers `{ id, contentType, cached }`; `GET` sends `Cache-Control: private, max-age=31536000, immutable` and an ETag (private because the endpoint needs the session cookie).

### 6.7 Account and settings

**S14. As the only user, I sign in with a configured password.**

- `POST /api/auth/login` with `password`. Comparison is constant-time against the configured value. Success sets an HttpOnly, Secure, SameSite=Lax cookie with a 30-day sliding expiration. Failure returns 401 with a generic message. The endpoint is rate-limited (5 attempts per minute per IP).
- `POST /api/auth/logout` clears the cookie.
- Every other `/api/*` endpoint except `/api/health` requires the cookie and returns 401 without it. The SPA redirects to the login page on 401.
- The application fails to start if no password is configured in a non-development environment.

**S15. The app tells the client which features are available.**

- `GET /api/me` returns the user id, `explanationLanguage`, and `features: { explanations: bool, speech: bool }`. A feature is `false` when its provider is configured as `Fake` in a non-development environment or is missing. The UI hides or disables the corresponding buttons.
- `PUT /api/me/settings` accepts `explanationLanguage` (BCP-47 language tag, 2–10 characters, for example `en`, `uk`, `ru`, `de`).

**S16. As the owner, I can see what the AI costs.**

- `GET /api/me/ai-usage?month=YYYY-MM` (default: current month, UTC) returns, per feature (`explanations`, `speech`) and per model: number of provider calls, number of requests served from storage, input and output tokens (speech: characters synthesised), estimated cost in USD, and p50/p95 provider latency. Only the current user's data is counted.
- Estimated cost is computed when a row is written, from a configured price table per model; a model without a configured price contributes tokens but a null cost, and the response says that the total is incomplete.
- The settings page shows these numbers for the selected month. The numbers are estimates and are labelled as such.

**S17. A public demo instance cannot be abused.**

- With `Demo:Enabled=true` the instance serves only the seeded sample documents (synthetic, D13). Every non-`GET` API request other than `/api/auth/*`, `/api/explanations*`, and `/api/speech/clips` returns 403 `demo_read_only` before reaching an endpoint: import, rename, delete, reading progress, vocabulary writes, and settings. Reading progress is not kept at all in the demo; the reader does not send it.
- A visitor enters without a password: `GET /api/demo` (anonymous) answers `{ enabled, repositoryUrl }`, the login page then offers *Open the demo*, which calls `POST /api/auth/demo` (404 on a normal instance; rate-limited like login) and gets a session cookie for the owner user.
- Explanations and audio are served only from storage pre-generated with the `--demo-warmup` switch; the demo's providers can only fail, so a cache miss or *Regenerate* returns 503 `explanation_unavailable` / `speech_unavailable`. A visitor can never cause a paid provider call. A demo does not record requests answered from storage (S16), so visitors do not grow the database. The warm-up (run once with real providers and `Demo:Enabled=false`; it refuses to run on a demo instance, and with a `Fake` provider unless `--allow-fake-providers` is given, writing nothing) seeds the samples, sets the explanation language to English, saves the selections of `samples/demo-warmup.json` as vocabulary so the reader underlines them, and stores their explanations and audio plus audio for their sentences. In the demo the action sheet hides *Save to Learning* and explains a miss ("only the underlined words") instead of offering *Retry*.
- A demo needs no provider keys; it keeps the provider types and voices of the warm-up, because the stored audio is keyed by them.
- Requests to `/api` are rate-limited per IP (`Demo:RequestsPerMinute`, default 60; 429 `rate_limited`); the UI shows a *Demo* banner linking to the repository and hides *Add text* and the rename/delete menu.

## 7. Important edge cases

| Area | Case | Expected behaviour |
|---|---|---|
| Import | Text with Windows line endings, BOM, tabs | Normalised as in S1; sentences never contain `\r`. |
| Import | Only headings, no body text | 400: text contains no sentences. |
| Import | Very long paragraph without terminal punctuation | One sentence; allowed. |
| Import | Dialogue with quotes: `„Komm!“, sagte er.` | Boundary after `er.`; not after `Komm!“,` because a comma follows. |
| Import | `Dr. Müller kam.` / `Mr. Smith left.` | One sentence (abbreviation list). |
| Import | `Er kam am 3. Oktober.` | Not split at `3.` (period after a short number is never a boundary). |
| Import | Same text pasted twice | 409 with existing document id; the UI offers to open it. |
| Import | Same text in a different language | Allowed; separate documents. |
| Import | EPUB with DRM or a corrupt archive | 400 `epub_invalid`; nothing is stored. |
| Import | EPUB with every chapter in one file (common in Project Gutenberg editions) | One section per table-of-contents entry, split at the targeted element ids. |
| Import | EPUB converted from plain text, without headings or a table of contents (chapters as paragraphs such as `Erstes Kapitel`) | S2's chapter-line rules create the sections, as for pasted text. |
| Import | EPUB whose spine contains only images (picture book, scanned book) | 400: text contains no sentences. |
| Import | EPUB with front matter (cover, title page, copyright page) | Imported as short sections; the reader starts at the first section. Skipping front matter automatically is not attempted. |
| Reader | Document with one very long section (whole novel without headings) | Must still open; performance is *validate through usage*; virtual scrolling is a possible follow-up. |
| Progress | Two tabs open on the same document | Last write wins; no conflict handling. |
| Selection | Word containing an apostrophe or hyphen (`don't`, `Baden-Württemberg`) | One token. |
| Selection | Selection starting in one sentence and ending in the next | Clamped to the starting sentence. |
| Selection | Selection is only punctuation or digits | Explain and Listen allowed; Save is disabled. |
| Vocabulary | Same headword in `de` and `en` | Two separate items. |
| Vocabulary | Save `ging` with headword `gehen` from two different documents | One item `gehen` with two encounters and two surface forms. |
| Vocabulary | Headword edited to collide with an existing item | 409; user is told to delete or merge manually. |
| Vocabulary | Document deleted after saving | Encounter keeps sentence text and document title; the link to the reader is hidden. |
| Explanation | Provider returns extra or missing fields | Missing required fields → invalid output; the adapter retries once within its two-attempt limit, then the API returns 503. Unknown extra fields are ignored. |
| Explanation | Stream interrupted by the client (tab closed) | The server cancels the provider call; nothing is stored unless the result was already validated. |
| Explanation | Second attempt after invalid output during streaming | `reset` event, then fields from the second attempt; the client never shows a mix of both attempts. |
| Explanation | Same word selected twice in the same sentence | Second call is served from storage; `cached: true`. |
| Explanation | Same word in a different sentence | New provider call; different sentence id, different key. |
| Explanation | Same text imported again as a new document | Every sentence is new; explanations are generated again on request. Nothing is reused across documents. |
| Explanation | Prompt version bumped in code | Old rows stay for history; new requests generate fresh explanations. |
| Speech | Same text with different spacing (`guten  Tag` vs `guten Tag`) | Same clip: whitespace is trimmed and collapsed before the cache key is computed. |
| Speech | Same text with different casing (`IT` vs `it`) | Different clips: casing is significant because it can change pronunciation, especially of abbreviations. |
| Speech | Provider not configured | `features.speech = false`; button hidden; direct API call returns 503. |
| Speech | The same new text requested twice at once (double tap) | One clip is stored; both requests get its id. |
| Auth | Password changed in configuration | Existing cookies remain valid until expiry; acceptable for a personal deployment. |

## 8. Data that must be persisted

Field-level detail lives in [ARCHITECTURE.md](ARCHITECTURE.md#domain-model). This is the product-level list.

| Record | Owned by user | Purpose |
|---|---|---|
| User | – | identity anchor, explanation language |
| Document | yes | title, language, original normalised text, content hash, word count, created at |
| Section | via document | order, title |
| Sentence | via document | order, paragraph index, text |
| ReadingProgress | yes | one per document: section, sentence, updated at |
| VocabularyItem | yes | language, headword, normalised headword, status, timestamps |
| WordEncounter | via item | sentence, section, and document references (all nullable, cleared when the document is deleted), surface form, sentence text snapshot, document title snapshot, note, created at |
| GeneratedExplanation | yes | cache key, sentence reference (required; deleted with the sentence), kind, selected text, context text, result JSON, provider, model, prompt version, token usage, estimated cost, latency, created at |
| AiCacheHit | yes | feature, model, time of a request answered from storage (S16) |
| AudioClip | shared cache | cache key, language, text, provider, voice, content type, audio bytes, created at |

Nothing about the user's password is stored in the database.

## 9. Deliberately postponed

Kept in the roadmap, intentionally absent from the MVP, and not to be prepared for in code beyond what [ARCHITECTURE.md](ARCHITECTURE.md) says about extension points:

- LanguageProfile with CEFR level and per-language settings (arrives with adaptation)
- Lexeme / lemma / part-of-speech as separate concepts (headword string is enough until review or adaptation needs more)
- automatic detection of vocabulary items in new texts, unknown-word highlighting
- review scheduling and familiarity scores
- adaptation, side-by-side view, evaluation datasets for adaptation (an evaluation dataset for *explanations* is part of the MVP, Slice 9)
- background processing, job status, retries beyond the adapter's two attempts
- full-text search, embeddings, RAG
- STT, recording, pronunciation feedback
- user-selectable voices, TTS speed on the server
- per-language explanation language, translation-only mode
- file upload (.txt/.md), URL import (EPUB upload is in the MVP)
- multi-user identity, registration, OAuth

## 10. Open product questions

These need real usage, not more specification. Defaults are chosen so that coding can start.

| Question | Default for the MVP | How it will be validated |
|---|---|---|
| Is sentence-level explanation useful, or is word/phrase enough? | Implement all three kinds; same endpoint | Count how often each kind is used after a few weeks |
| Is `Known` status used at all without highlighting? | Keep it; it is one enum value | If unused, it stays harmless until Phase 2 needs it |
| How much context should an explanation receive? | Sentence ± 1 neighbour | Compare explanation quality on pronoun-heavy sentences |
| Should meaning notes live on the encounter or on the item? | Encounter (meaning depends on context) | See whether notes diverge across encounters |
| Is server-side TTS worth its cost versus browser speech synthesis? | Server-side with cache | If quality or cost disappoints, a browser fallback is a small frontend-only change |
| Do long single-section documents need virtual scrolling? | Plain rendering | Import a full public-domain novel and read it on a phone |
| Which touch gestures are right for word / phrase / sentence selection? | Tap / native selection / long press | Daily use on a phone; adjust freely, the API does not care |
