# Calendar refit and scoped data qualification

The previous expanding-history fraction kept fitted parameters several years behind the evaluation period. This controlled experiment changes the training calendar while retaining the target, universe, features, seed, model capacities and candidate grids. It does not establish profitable trading or authorize promotion.

`ProducerCalibrationMonths`, `MacroMlOptions.CalibrationMonths` and `LearnedEnsembleOptions.CalibrationMonths` are optional. Null preserves legacy partitioning and serialized model identities. This experiment fixes them to 12 calendar months before evaluating outcomes.

Source OOF producers fit before the calibration boundary preceding `WeightSelectionStart`; they emit the unchanged historical selection window. Their artifacts use the `oof-` prefix. Final Technical/Fundamental producers run an independent inner search and refit before `TestStart`, with calibration starting 12 months earlier. Normal artifact names always refer to the final pre-test models. Consumers replay OOF forecasts against their original OOF artifacts and use the final models for test forecasts. Earlier outer-period observations can enter later chronological fitting only after their labels mature; external issuers never enter fitting.

A fixed calibration period still withholds approximately one year from parameter fitting. It is an explicit first controlled correction, not a claim that this lag is optimal. Macro anchors remain January/July. The meta-model learns only from genuine retained OOF source predictions, with purged fitting/calibration and all labels mature strictly before its test boundary.

Before any source fit, `data-certificate.json` binds the price and SEC manifest hashes, validates every fundamental snapshot, and independently recomputes all eligible session-based labels and their maturity dates. Each source stage's `support.json` includes certificates binding the actual development-only fitting/calibration row keys, returns, maturity dates and source hashes; invalid partitions fail closed. Support thresholds remain unchanged.

Before the real campaign, reconcile qualified OHLC with captured Yahoo chart responses, verify capture and input hashes, check SEC CIK identities, and reproduce native macro vintages from the exact ALFRED captures:

```bash
python scripts/qualify-calendar-data.py CORPUS NATIVE_VINTAGES.json qualification.json MACRO_EARLY_CORPUS MACRO_LATER_CORPUS
```

Use the retained 2006 corpus and the former campaign's exact folds. Bind the two paths in `request.template.json`, preserve the input hashes in `protocol.v1.json`, and require successful qualification before executing:

```bash
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- study request.json NEW_BASE_OUTPUT
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- macro-meta-study NEW_BASE_OUTPUT NATIVE_VINTAGES.json research/calendar-refit/macro-options.v1.json research/calendar-refit/meta-options.v1.json research/expanded-learning-2006/assets.v1.json NEW_META_OUTPUT
python scripts/analyze-macro-meta.py NEW_META_OUTPUT independent-metrics.json
```

The macro study natively replays source test predictions and OOF producer forecasts before accepting them. Compare old/new forecasts only on identical symbol/date/fold keys, classes and macro coverage. Report date-weighted log loss/Brier for priors, raw/calibrated experts and TF/TFM; use horizon-length blocks for descriptive uncertainty. Do not select a calendar or new model from these already-inspected test outcomes.

Macro vintage resolution computes the latest availability once per observation. This removes repeated historical scans while preserving conflict rejection, deterministic tie resolution and feature identities; the campaign must verify unchanged macro feature snapshots against the parent.

Qualification is scoped research evidence, not independent vendor certification: current prices have one vendor, dividends are absent, the universe is survivorship-selected, historical availability is reconstructed from captures ingested in 2026, and the outer periods have already been inspected. Missing fundamental/macro features remain explicit exclusions or fallbacks. Full point-in-time ingestion and independent cross-vendor reconciliation remain future work.
