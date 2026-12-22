# Sample texts

Texts imported by the development seed (`DevelopmentSeeder`). The language comes from the folder name (`de/`, `en/`); the title comes from the first line of the text.

Provenance rule (see `docs/DECISIONS.md`, D13): every file here is either synthetic or carries an explicit source and licence note in this table. User-imported text is never committed.

| File | Language | Provenance |
|---|---|---|
| `de/der-kleine-hafen.md` | German | Synthetic. Written for this repository; not taken from or based on any third-party text. |
| `en/the-lighthouse-keeper.md` | English | Synthetic. Written for this repository; not taken from or based on any third-party text. |

The texts deliberately contain abbreviations, ordinals, decimal numbers, dialogue quotes, ellipses, and headings so that the seeded documents exercise the sentence and section splitting rules in `docs/MVP_SPEC.md` (S2, S3).

`demo-warmup.json` lists the selections the public demo pre-generates with `--demo-warmup` (MVP_SPEC S17): each names the exact sentence of a sample text, the selection, its kind, and the headword it is saved under, so the demo underlines exactly the words that have stored explanations and audio.

