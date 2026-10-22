# Technical learning preparation kit

This kit prepares the learning plan for the existing multiclass engine. **No market learning campaign has been executed by creating these files.** Every supplied request has an empty `Series` array. The long-term template also has no folds; these are intentional blocking placeholders.

Read the [BA/ML protocol](../../docs/TECHNICAL_LEARNING_PLAN.md) and [engine configuration guide](../../docs/TECHNICAL_MULTICLASS_FORECASTS.md).

## Contents

| File | Purpose |
|---|---|
| `scope.json` | Initial equity-ETF training/external-asset universe, target conventions, source scope and known blockers |
| `data-qualification.csv` | Ten documented reference assets; actual compatible OHLC properties remain unestablished |
| `campaign.short.development.template.json` | Five-session, six-fold retrospective development request |
| `campaign.medium.primary.template.json` | Primary63-session request with8-year training requirement; expected to fail current-depth qualification |
| `campaign.medium.exploratory.template.json` | Explicit six-year/one-year exploratory alternative; does not satisfy the primary protocol |
| `campaign.long.development.template.json` |252-session definition; blocked until reviewed historical folds are available |
| `qualification.template.json` | Unapproved input-hash-bound OHLC/calendar receipt template |
| `selection-policy.json` |18 declared development configurations, hard maximum20 unique trials per horizon |
| `acceptance-policy.json` | Proposed proper-score, uncertainty, calibration and multiplicity gates |
| `prospective-policy.json` | Prepared but inactive prospective design; no backdated registration |
| `results.template.json` | Unexecuted result record with null metrics and false scientific gate |
| `experiment-ledger.csv` | Empty ledger for every attempted configuration, including failures |
| `prospective-ledger.csv` | Empty append-only forecast/outcome ledger schema |
| `backlog.csv` | Owners, remaining work and acceptance criteria |

No market rows, credentials, vendor payloads or fabricated probabilities are included.

## 1. Produce qualified input, preserving original evidence

Export a local JSON array of the existing `TechnicalMlSeries` shape: `Symbol`, `Currency`, `PriceConvention`, and ordered `Bars` with `Session`, actual UTC `AvailableAt`, positive coherent `Open/High/Low/Close`, and optional qualified volume. The price convention must be `SplitAdjustedOHLCNoDividends`.

The approved close/gross-reinvestment reader does **not** produce those OHLC inputs. Do not manufacture Open/High/Low from Close; do not pass a reinvestment wealth index as an adjusted OHLC series. The qualification task must review original native captures, consistent split-only treatment of all four fields, full session-calendar coverage, adjustment knowledge and actual capture times. Current-vintage reconstruction is not historical prospective capture.

Complete a copy of `qualification.template.json` with the exact SHA256 of the local input bytes, qualified selected symbols, verified calendar status and the reviewed evidence reference. Never set `CalendarVerified` merely to bypass the guard. A receipt binds operator assertions to inputs; it is not an independent financial certificate.

Compute the local input hash without changing the file:

```sh
python -c "import hashlib,pathlib; print(hashlib.sha256(pathlib.Path('qualified-series.json').read_bytes()).hexdigest().upper())"
```

Leave volume unqualified when its provenance is unavailable. The engine's availability mask preserves that missingness.

## 2. Audit and materialize a short-term request

From repository root, using a fresh output directory:

```sh
python scripts/prepare-technical-learning.py --data qualified-series.json --qualification qualified-input-receipt.json --template research/technical-learning/campaign.short.development.template.json --symbols SPY QQQ VGK --minimum-training-years 5 --output research-results/short-preparation-001
```

The helper verifies the hash-bound qualification declaration, actual finite/coherent UTC bars, ordering, currencies,220-bar warm-up, complete declared selected assets, exact absolute forward-return class counts, label maturity, chronological purges, fold boundaries and actual purged training span. It does not fetch or alter source data. Only the selected training assets enter the generated request; held-out assets remain in the original file.

Outputs:
- `audit.json`: real per-asset and per-fold support and blockers.
- `class-support.csv`: per-partition counts.
- `input-receipt.json`: exact data/template/qualification hashes and actual preparation time.
- `request.json`: produced **only** when the preparation audit passes.

Exit0 means preparation passed; exit2 means audit blockers. Invalid receipts and existing output directories fail before request creation. All reports retain `PredictiveValidation=NotEstablished`. This lightweight auditor does not calculate all fifty features; the native campaign remains responsible for its feature and full protocol validation.

## 3. Execute the declared development campaign

```sh
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- --trend-campaign research-results/short-preparation-001/request.json research-results/short-run-001
```

Keep the exclusive plan, reports, models, source revision and preparation receipt together. Record the attempt in `experiment-ledger.csv`, including failure. This is a development run, not confirmation.

For the medium exploratory template use `--minimum-training-years 6`. For primary medium use8. Do not reduce that minimum without registering a separate deviation. Long-term preparation requires10 years of actual purged training, three calibration years and reviewed test folds; its empty folds deliberately block the current template. Never invent earlier history or set a future evaluation cutoff to get it through.

## 4. Apply the predeclared development search

Materialize each of the18 configurations in `selection-policy.json` as its own request before fitting it, with selected feature names and supported Training fields. Keep the target/cost/seed fixed. Repeat the same fold dates for each candidate; there are18 unique settings, not18 attempts per fold hidden from the ledger.

The [execution guide](../../docs/TECHNICAL_LEARNING_EXECUTION.md) provides `scripts/technical-learning.py search`, which materializes and executes the bounded grid with exact request receipts and a complete trial ledger. Selection uses development-only results, then freezes a candidate for future confirmation. A label/class change is another target and experiment. Feature periods/formulas remain the versioned catalog; this kit configures their selection.

## 5. Evaluate held-out assets without retraining

EWJ/EWH may be scored only using artifacts trained/calibrated on SPY/QQQ/VGK. Never add them to a campaign's fitting `Series` to obtain a supposedly external test.

The native campaign accepts disjoint `EvaluationSeries` for historical batch scoring and writes per-row probabilities plus separate external results. `scripts/technical-learning.py evaluate` computes independent paired date-block diagnostics. The fixed pilot adds EWJ/EWH only after configuration selection. The existing `--trend-predict` command serves one exact available future decision; prospective issuance and outcomes can be journaled with `scripts/technical-prospective.py`. `results.template.json` stays an empty template; actual executions write their own dated artifacts.

## 6. Activate prospective confirmation

Review the proposed primary metric, references, class support, block rules, trial budget and per-horizon scope before activation. Fill the actual registration timestamp, qualified input identity and selected model IDs. Start on the first eligible decision **after** that registration, never by backdating the proposed2026-10-21 date.

Maintain the prospective ledger append-only. Outcome availability follows the actual horizon exit. Evaluate the declared cohorts, retaining uncertainty and failed gates. The software's minimum class support does not certify scientific power.

## 7. Restore simultaneous serving only from complete matching manifests

Separate campaigns may produce one-horizon model sets. Assemble the selected intact horizon/model pairs into a `TechnicalTrendModelSet` with every intended declared horizon, preserving each artifact unchanged. The analysis service validates exact configuration compatibility and ordered horizons at one common observed decision.

A missing long-term artifact means the full short/medium/long manifest is unavailable; do not fabricate a long distribution or silently present a partial bundle as complete. An explicitly registered short/medium-only manifest is a different declared scope. This kit does not automatically promote, deploy or trade candidates.

