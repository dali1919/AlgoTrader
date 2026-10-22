# Configurable multiclass and simultaneous horizon forecasts

The technical ML module supports a separately trained and calibrated distribution for each declared horizon. The binary classifier and its registry remain available. Multiclass models are research candidates: their validation and likelihoods do not grant trading authority or establish predictive superiority.

## Defaults and target meaning

| Name | Sessions | Ordered upper-inclusive return boundaries |
|---|---:|---|
| Short | 5 | -3%, -1%, +1%, +3% |
| Medium | 63 | -15%, -5%, +5%, +15% |
| Long | 252 | -30%, -10%, +10%, +30% |

These are editable starting values, not fitted thresholds. The default class order is `StrongBearish`, `Bearish`, `Neutral`, `Bullish`, `StrongBullish`. With `UpperInclusive`, exactly -15% belongs to the first medium-term class and exactly +5% to Neutral. `LowerInclusive` assigns exact boundaries to the next class instead. Every finite target belongs to exactly one class.

`AbsoluteNetReturn` predicts next-open-to-horizon-close net price return. `BenchmarkExcessReturn` predicts asset net price return minus benchmark net price return over exactly matching sessions. A relative Bullish class describes excess return; it does not necessarily predict a rising asset price. Prices use the existing split-adjusted, no-dividend convention. Costs, benchmark, currency and horizon are explicit. Missing endpoints produce no mature label; no future data is filled in.

The numerical examples in this document are configuration, not measured probabilities.

## JSON configuration

Generate a template exposing every supported multiclass option:

```sh
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- --trend-defaults new-trend-request.json
```

Supply the qualified `Series`, optional `Benchmark`, actual `Folds`, `DatasetVersion` and `EvaluationCutoff` before execution. Empty series/folds in the template are deliberate required inputs, not a fabricated dataset. Paths must be new; templates, plans and forecasts are never overwritten.

Each entry in `Horizons` accepts:

| Setting | Meaning |
|---|---|
| `Name`, `HorizonSessions` | Safe unique label and positive trading-session horizon; any nonempty set of distinct horizons is supported |
| `Classes`, `Boundaries`, `BoundaryRule` | Ordered unique class names, strictly increasing finite cut points, UpperInclusive or LowerInclusive; number of classes is configurable, with at least two |
| `TargetKind`, `BenchmarkSymbol`, `Currency` | Absolute or benchmark-relative economic target and matching source convention |
| `RoundTripCostBps`, `BenchmarkCostBps` | Explicit multiplicative return haircuts |
| `Features` | Nonempty unique selection from the versioned fifty-feature catalog; null selects all |
| `MinimumClassSupport` | Positive minimum observations per class in both training and calibration; default10 |
| `Seed` | Model random seed |
| `Training` | Tree iterations, leaves, minimum examples per leaf, learning rate, threads; logistic iterations and L1/L2 regularization |
| `Calibration` | Enabled flag, inverse-temperature bounds, search iterations and probability floor |

For example, this horizon uses three classes, ten sessions and only selected catalog features:

```json
{
  "Name": "TenSessions",
  "HorizonSessions": 10,
  "Classes": ["Down", "Flat", "Up"],
  "Boundaries": [-0.02, 0.02],
  "BoundaryRule": "UpperInclusive",
  "Features": ["return5", "rsi14", "atr14Relative"],
  "TargetKind": "AbsoluteNetReturn",
  "RoundTripCostBps": 20,
  "MinimumClassSupport": 10,
  "Training": {
    "LightGbmIterations": 80,
    "NumberOfLeaves": 7,
    "MinimumExampleCountPerLeaf": 10,
    "LearningRate": 0.05,
    "NumberOfThreads": 1,
    "LogisticIterations": 100,
    "LogisticL1Regularization": 0,
    "LogisticL2Regularization": 0.01
  },
  "Calibration": {
    "Enabled": true,
    "MinimumInverseTemperature": 0,
    "MaximumInverseTemperature": 10,
    "SearchIterations": 80,
    "ProbabilityFloor": 1e-15
  }
}
```

`Algorithms` selects `LightGbm`, `LogisticRegression` or both. `ForecastAlgorithm` fixes which produces the forecast bundle, independently of test results. `ForecastFoldId` optionally fixes a declared fold; otherwise the chronologically last fold is used. `Folds` explicitly declares calibration start, test start and test end; test windows cannot overlap. Every horizon has independent label-maturity purging using its own horizon. The common `EvaluationCutoff` must already have occurred.

All supported configuration is external JSON. Indicator formulas, the fifty-feature catalog's periods, the finalized OHLC contract and financial integrity rules remain versioned source contracts. `Features` selects catalog inputs; it does not redefine indicator formulas. Excluded features are zeroed before both fitting and inference, retaining the existing ordered vector schema. Changing the catalog requires a new feature schema. Mathematical/causality invariants cannot be disabled by configuration.

## Train, validate and predict

```sh
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- --trend-campaign trend-request.json new-trend-campaign
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- --trend-predict new-trend-campaign/modelset.json qualified-series.json 2026-10-19T20:00:00Z new-forecast.json
```

Use an exact available decision timestamp from the supplied series, strictly after every model's calibration knowledge. The analysis service computes one causal feature snapshot at that decision and returns all declared horizons together, ordered by session count. Each horizon includes target and model IDs, target kind, benchmark, costs, boundaries, boundary rule, model knowledge time and named class probabilities summing to one. Source currency must agree within a bundle; each horizon explicitly declares its own target and cost assumptions. The campaign supplies one qualified benchmark series for any relative targets. Class labels and thresholds may differ across horizons. No expected-return estimate is inferred from arbitrary class midpoints.

The campaign writes an exclusively created plan before any feature materialization or training. It freezes the configuration, records resolved settings and request hash, then truncates source/benchmark bars at the evaluation cutoff. Real native ML.NET LightGBM multiclass and/or maximum-entropy logistic pipelines learn return classes, with explicit numeric class mapping in ascending order. The logistic normalizer sees training only. Independent temperature scaling sees the purged calibration partition only; disabling it retains normalized native probabilities and is recorded in the model.

Every model is serialized and reopened before evaluation. The report retains multiclass log loss, Brier score, training-frequency comparator scores, confusion matrix and per-class support/Brier/mean probability/observed frequency, independently for every fold, horizon and algorithm. The comparator uses past per-asset class frequencies, with past pooled frequencies for previously unseen assets. Neither thresholds, features, algorithm nor forecast fold are chosen using outer-test results.

`modelset.json` contains every declared horizon and its preselected candidate. `TechnicalTrendAnalysisService` is registered by `AddTechnicalMachineLearning()`. It accepts that manifest and refuses missing/duplicate models, altered configuration, broken model hashes, incompatible schemas, currencies or economic conventions, stale/future decisions, and in-sample inference. It returns no partial distribution or invented probabilities when required models are unavailable. Insufficient class support fails the campaign with an explicit error; a longer-horizon model therefore needs substantially more mature history.

The existing binary SQLite lifecycle and promotion rule are not reused to promote multiclass candidates: binary Brier comparisons and binary current models are different contracts. This increment provides offline multiclass research campaigns and simultaneous inference, not automatic multiclass promotion or a scheduled source integration. The final bundle is written only after all declared models and evaluations succeed. `PredictiveValidation` remains `NotEstablished`.

## Development search and evidence exports

The [learning execution guide](TECHNICAL_LEARNING_EXECUTION.md) documents the bounded development search, exact request receipts and independent multiclass diagnostics. Optional `EvaluationSeries` must be disjoint from fitting instruments. The campaign writes per-row `observations.jsonl` and separate `ExternalResults`; the frozen training/calibration partitions alone fit models and references. An outer search can choose configurations from development fold scores, which consequently cannot be presented as untouched confirmation.

## Verification

NUnit exercises exact class boundaries, invalid/custom configurations, both real native trainers, serialized reload, explicit class order despite reversed training rows, three-class feature masking, independently calibrated probabilities, absent-class and temporal rejection, absolute and benchmark-relative three-horizon OHLC campaigns, identical results after future-bar mutation, complete-bundle enforcement and configuration immutability. Existing binary lifecycle tests and CI coverage thresholds remain unchanged.

