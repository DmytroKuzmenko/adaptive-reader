# Explanation model comparison

| Setting | Value |
|---|---|
| Date (UTC) | {date} |
| Provider | {provider} |
| Prompt version | {prompt version} |
| Judge | {judge model} ({judge prompt version}) |
| Dataset | {file, number of cases, sha256} |
| Counted as spent / limit | {USD} / {USD} |
| Complete | {yes or no} |

## Prices and expected cost

| Model | USD per 1M tokens, in / out | Expected explanations, {n} cases | Expected judge | Expected total | Price read from |
|---|---|---|---|---|---|
| {model} | {USD} / {USD} | {USD} | {USD} | {USD} | {links} |
| Judge: {judge model} | {USD} / {USD} | – | – | – | {links} |

Expected for the whole comparison: {USD}. Prices read on {date}.

## Results

| Model | Cases run | Pass every check | Mean judge (1–5) | Latency p50 / p95 | Cost, explanations / judge |
|---|---|---|---|---|---|
| {model} | {n of n} | {ratio} | {score} | {ms} / {ms} | {USD} / {USD} |

## Decision

Not made by the harness. The owner writes the chosen model and the reason here.

## Explanation evaluation: {model}

| Setting | Value |
|---|---|
| Date (UTC) | {date} |
| Provider / model | {provider} / {model the provider reported} |
| Prompt version | {prompt version} |
| Judge | {judge model} ({judge prompt version}) |
| Dataset | {file, number of cases, sha256} |
| Cases run | {n of n, and why it stopped} |
| Counted as spent / limit | {USD} / {USD} |

### Summary

| Metric | Value |
|---|---|
| Cases passing every deterministic check | {ratio} |
| Schema | {ratio} |
| Headword | {ratio} |
| Part of speech | {ratio} |
| Explanation language | {ratio} |
| Mean judge score (1–5) | {score} |
| Latency p50 / p95 | {ms} / {ms} |
| Tokens in / out | {n} / {n} |
| Estimated cost (explanations / judge) | {USD} / {USD} |
| Provider failures | {n} |

### By language and kind

| Group | Cases | Pass | Mean judge |
|---|---|---|---|
| {language and kind} | {n} | {ratio} | {score} |

### Cases that need attention

| Case | Selection | Failed checks | Judge | Output |
|---|---|---|---|---|
| {case} | {selection} | {checks} | {score and reason} | {headword and translation} |

Deterministic checks decide pass or fail; the judge score is a second opinion from a model and is not ground truth (DECISIONS D17).
