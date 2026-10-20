# Technical machine learning challenger

This module implements a separate, CPU-based research candidate alongside the static technical scoring solution. It does not modify the existing research certificates, original datasets, directional target or static scoring PR. Its main dependency is ML.NET 4.0.2 with the matching LightGbm package; no Python runtime, LLM calls or paid service is required.

## Target and input contract

The first target is **P(net price return > 5% over 63 sessions)**. A row is observed after a finalized daily close at `AsOf`; entry is the next session's open and exit is the close at decision index + 63. The return is `exitClose / entryOpen * (1 - RoundTripCostBps / 10000) - 1`. Round-trip cost is a multiplicative haircut of terminal wealth; it is a simplified commission/slippage assumption, not a market impact model. The target threshold, horizon and costs are explicit protocol fields.

A probability of 30% does not imply a 70% chance of loss: the complementary class includes positive returns below the target. No `[-1,1]` directional conversion is made. This is not a dividend-inclusive total-return target or a relative benchmark target.

Input is a JSON `TechnicalMlCampaignRequest`. Each `TechnicalMlSeries` carries a symbol, `PriceConvention="SplitAdjustedOHLCNoDividends"` and ordered `Bars`, each containing `Session`, UTC `AvailableAt`, `Open`, `High`, `Low` and `Close`. All OHLC must use the same split convention. This importer does not adjust corporate actions or certify a provider. Availability must fall on the session's UTC date; later-arriving data are rejected by this deliberately conservative first contract rather than used to simulate an unavailable next-open entry. Calendar correctness and exchange session identity remain the caller's responsibility.

The current production corpus must be explicitly transformed and qualified before use. No retrospective provider snapshot is asserted to be historical-as-known. The module has **not** executed a real-market benchmark in this change.

## Features

Fourteen continuous features: relative gaps to SMA20/50/200, SMA50 relative slope over ten sessions, Wilder RSI14, MACD(12,26,9) and its histogram divided by close, ATR14/close, ADX14/100, returns5/20/60, daily historical sample volatility20 and Bollinger20,2 width. EMA uses SMA initialization; Wilder gain/loss/TR starts with actual variations1..14, and initial ADX averages DX14..27. Features start at index219; EMA/MACD seeds have settled but remain explicitly deterministic. Constant price returns RSI0.5, ATR0 and ADX0.

SMA500 is deliberately a separate future ablation rather than a silent substitution for the image's SMA200. Volume and OBV are excluded until the project's volume qualifications are resolved. No model pretends to access order flow.

## Training, calibration and replay

The campaign trains both a regularized ML.NET SDCA logistic baseline and LightGBM (80 iterations, seven leaves, minimum leaf20, rate0.05, one thread, configured seed). Parameters are fixed before evaluation, not searched against the test set. Logistic normalization is fitted on train only.

Every fold specifies `CalibrationStart`, `TestStart`, `TestEnd` and the common `EvaluationCutoff`. Partitions are made on timestamps across all instruments. Training requires labels to end strictly before calibration starts; calibration requires outcomes strictly before test starts. Test labels must be mature at the evaluation cutoff. Overlapping test windows, duplicate instrument/time rows and one-class fitting partitions are rejected. Each fitting partition requires at least 40 mature rows and both classes; this is only a numerical guard, not evidence of statistical power.

A separate regularized sigmoid calibrator is fitted on independent calibration margins, never on training or test outcomes. The gradient convergence criterion is 1e-5, with a 10,000-iteration cap; failure prevents issuing a model. Diagnostics are retained. Inference requires a decision strictly after the latest calibration outcome; a model from the future cannot be replayed on an earlier row.

Artifacts contain the serialized ML.NET pipeline, separate calibration coefficients, feature order, price convention, protocol, fitting counts, knowledge limits and dataset hash. The model identity hashes all fields, including the pipeline and calibrator. Reopened artifacts are validated before inference. This detects accidental corruption, not malicious replacement by someone who can recompute hashes; no cryptographic signature or production authorization is claimed.

`AddTechnicalMachineLearning()` registers `TechnicalMlTrainer` and `ITechnicalMlPredictor` with DI. A call creates a local prediction engine, allowing the singleton service to handle concurrent callers without sharing a non-thread-safe engine. `PredictMany` amortizes loading for batch inference. No retraining occurs on an API request.

## Run

```bash
dotnet run --project tools/AlgoTrader.Technical.ML.Runner/AlgoTrader.Technical.ML.Runner.csproj -- campaign-request.json new-output-directory
```

A request has the following shape (series requires at least 220 real bars, omitted here):

```json
{
  "DatasetVersion": "qualified-price-snapshot-v1",
  "Series": [],
  "Protocol": { "HorizonSessions": 63, "TargetReturn": 0.05, "RoundTripCostBps": 20, "Seed": 1919 },
  "Folds": [{ "Id": "2024-q1", "CalibrationStart": "2022-01-01T00:00:00Z", "TestStart": "2024-01-01T00:00:00Z", "TestEnd": "2024-04-01T00:00:00Z" }],
  "EvaluationCutoff": "2025-01-01T00:00:00Z"
}
```

The directory must not already exist. The full request is archived before fitting. Each fold writes logistic and LightGBM model JSON files, then evaluates their reopened exact artifacts. `report.json` contains model and training-frequency Brier, log-loss, ten calibration bins with counts/mean probability/observed frequency, fold/algorithm identity and all out-of-sample predictions. Empty bins carry null frequencies. `PredictiveValidation=NotEstablished` and retrospective status remain explicit regardless of the numeric result.

## Verification and limits

NUnit covers next-open entry, exact horizon and cost boundary, null tail labels, future feature perturbation, timestamp purging across two assets, seed/reference indicators, invalid adjustments, both real ML.NET trainers, reload parity, artifact tampering, future-model rejection and an offline synthetic OHLC end-to-end campaign. Local execution uses NUnitLite because the host's standard CLI/VSTest encounters Process metadata failures; normal solution build, adapters and coverage remain blocking in CI. The initial red checks showed missing trainer/predictor types and then rejected inconsistent fixture labels; the green fixture uses the exact >5% target.

Synthetic success validates plumbing, not market performance. Three-month labels overlap and instruments are correlated. Before adoption, run real qualified data with predeclared folds, paired baselines, block uncertainty analysis, class balance and regime/asset stability; define capital allocation and overlapping positions before interpreting trading returns. This module supplies research probabilities and diagnostics, not an automatic trading strategy, calibrated prospective reliability, or certified predictive advantage.
