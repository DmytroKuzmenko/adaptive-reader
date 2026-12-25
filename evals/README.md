# Explanation evaluations

An offline harness that measures how well the explanation feature works, per model and prompt version (DECISIONS D17). It runs the **production** adapter and prompt (`ChatClientExplanationProvider`, `ExplanationPrompts`), not a copy, over a fixed dataset, and writes a Markdown report.

## What is measured

| Check | Kind | Passes when |
|---|---|---|
| Schema | deterministic | the model returned valid structured output (after at most two attempts) |
| Headword | deterministic | the dictionary form matches one of the expected forms (`stand … auf` → `aufstehen`); articles, `to`, and placeholders like `jemandem` are ignored |
| Part of speech | deterministic | the label contains the expected keyword (`verb`, `noun`, `idiom`, …) |
| Explanation language | deterministic | meaning, translation, and grammar note are written in the learner's explanation language (script check, 80 % of letters) |
| Paraphrase language | deterministic | the simple paraphrase is in the language of the text, not in the explanation language |
| Judge score | model-graded (`judge-v1`) | 1–5: does the explanation convey the reference meaning, for the selection rather than the whole sentence |

Deterministic checks decide pass or fail; the judge is a second opinion and never overrides them. The report also gives latency p50/p95, tokens, and estimated cost (from the price table, see below), by language and kind, and lists the cases that need attention.

## Dataset

`datasets/explanations.jsonl`: 44 cases, 26 German and 18 English, written for this project (synthetic text, DECISIONS D13). They target what a reader actually trips over: separable verbs (`rufe … an`), strong past forms, case endings (`Kindern`, `Vaters`), comparatives, false friends (`bekommen`, `Gift`, `actually`), words whose meaning depends on context (`Schloss`, `bank`, `run`), reflexive and phrasal verbs, idioms, and whole sentences with word order, passive, and conditionals. The explanation language varies (Russian, English, German) because it is a user setting.

The file's SHA-256 is printed in every report, so two reports are comparable only when it matches. Add cases at the end; never change an existing case without a reason in the commit message.

## Candidates and cost

[candidates.json](candidates.json) holds the models to compare, one judge for all of them, and the prices with their sources. Prices read on 2026-12-25, USD per million tokens; the vendor's page and OpenRouter showed the same numbers.

| Model | Input / output | Expected, 44 explanations | With the judge | Price from |
|---|---|---|---|---|
| `mistralai/mistral-small-2603` (Mistral Small 4) | $0.15 / $0.60 | $0.01 | $0.12 | [Mistral](https://docs.mistral.ai/models/mistral-small-4-0-26-03), [OpenRouter](https://openrouter.ai/mistralai/mistral-small-2603) |
| `google/gemini-3.1-flash-lite` | $0.25 / $1.50 | $0.02 | $0.13 | [Google](https://ai.google.dev/gemini-api/docs/pricing), [OpenRouter](https://openrouter.ai/google/gemini-3.1-flash-lite) |
| `anthropic/claude-haiku-4.5` | $1.00 / $5.00 | $0.08 | $0.19 | [Anthropic](https://platform.claude.com/docs/en/about-claude/pricing), [OpenRouter](https://openrouter.ai/anthropic/claude-haiku-4.5) |
| Judge: `anthropic/claude-sonnet-4.6` | $3.00 / $15.00 | – | $0.11 per model | [Anthropic](https://platform.claude.com/docs/en/about-claude/pricing), [OpenRouter](https://openrouter.ai/anthropic/claude-sonnet-4.6) |

**Expected for the whole comparison: about $0.44** (264 calls). This is a calculation from the real prompts, not a measurement: 3 characters per token, 250 output tokens per explanation, 60 per grade, no retries. OpenRouter's fee for buying credits is not included.

Why these three: different vendors and price levels, and according to OpenRouter each one accepts what the adapter sends (`temperature`, a JSON schema, an output limit of 400 tokens). Models that think by default were left out: thinking counts towards the 400 tokens and can leave no answer. Gemini 3.1 Flash-Lite is the borderline case, it thinks at the level "minimal". The judge comes from the same vendor as one candidate; its score never decides pass or fail.

## The spending limit

`--max-cost <USD>` is required for every paid run and covers all models and the judge together.

- Before each call the harness computes the most it can cost (prompt bytes as tokens, full output, a retry). If that does not fit into what is left, the run stops and the report says how many cases were done.
- Calls that fail or are retried may be billed without a reported cost, so they count with that maximum.
- A model or judge without a price in `candidates.json` (or the application's `Providers:Pricing`) does not start, and neither does the rest of the comparison.
- Each request carries the price as OpenRouter's [`max_price`](https://openrouter.ai/docs/guides/routing/provider-selection), so a more expensive endpoint is not used. If a call still costs more than its maximum, the run stops.
- Three failures in a row also stop a model.

## Running the comparison

**What the owner sets:**

1. An OpenRouter account with credits, and a key made for this purpose with its own credit limit (a second barrier, on OpenRouter's side).
2. The key as the repository secret `OPENROUTER_API_KEY`. Never on the command line or in a file.
3. The amount. $1.00 leaves room over the expected $0.44.

**The launch:** GitHub → Actions → *Evaluate explanations* → *Run workflow*, `max_cost_usd` = `1.00`, the other fields empty. The report is the artifact `evaluation-report`.

The same from a terminal, with the key in the environment:

```bash
dotnet run --project evals/AdaptiveReader.Evals -- --provider openrouter --max-cost 1.00
```

Without `--out` the report goes to `evals/reports/<date>-comparison.md`. Commit reports that matter (a new model, a new prompt version). If prices are older than a few weeks, check the pages above first and update `candidates.json` with the date.

**Not verified without a paid call:** the adapter sends the output limit as `max_completion_tokens`, while OpenRouter lists only `max_tokens` for the Mistral and Gemini endpoints. Its documentation says both mean the same, but not whether `require_parameters` treats them as one. If it does not, these models are refused and stop after three cases.

Other options: `--model <vendor/model>` runs one model instead of the comparison, `--judge-model <vendor/model>` replaces the judge, `--limit 5` takes the first five cases, `--provider openai --model <model>` uses `OPENAI_API_KEY`.

| Exit code | Meaning |
|---|---|
| 0 | finished |
| 2 | refused before any call (no limit, no price, no key) |
| 3 | stopped early; the report is written and says why |

Without a model, for the pipeline itself (CI does this on every push). Fake answers fail most checks by design:

```bash
dotnet run --project evals/AdaptiveReader.Evals -- --provider fake --out /tmp/fake-report.md
```

## Reports

See [reports/](reports/); the shape of a comparison is in [reports/TEMPLATE.md](reports/TEMPLATE.md), and a test compares the two. No real-model report exists yet: it needs the author's OpenRouter key (DECISIONS D18, D19).
