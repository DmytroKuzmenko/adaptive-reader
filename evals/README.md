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

## Running

```bash
# Without a model: proves the pipeline (CI does this on every push). Fake answers fail most checks by design.
dotnet run --project evals/AdaptiveReader.Evals -- --provider fake --out /tmp/fake-report.md

# With paid models through OpenRouter (DECISIONS D19). The key comes from the environment only.
export OPENROUTER_API_KEY=...
dotnet run --project evals/AdaptiveReader.Evals -- --provider openrouter --model <vendor/model> [--judge-model <vendor/model>] [--limit 5]
```

Without `--out` the report goes to `evals/reports/<date>-<model>.md`. Commit reports that matter (a new model, a new prompt version). On GitHub, the *Evaluate explanations* workflow (`.github/workflows/evals.yml`, manual) does the same with the repository secret `OPENROUTER_API_KEY` and uploads the report as an artifact.

**Cost.** Each case is one explanation call plus one judge call, roughly a few hundred tokens each (88 requests per full run, so OpenRouter's free daily limit is not enough; paid models are used anyway). With OpenRouter the report uses the cost it returns for every call. For `--provider openai`, prices come from `Providers:Pricing:Models` in `src/AdaptiveReader.Api/appsettings.json` (the application uses the same table); without a price the report says "unknown" instead of guessing.

## Reports

See [reports/](reports/). No real-model report exists yet: it needs the author's OpenRouter key (DECISIONS D18, D19).
