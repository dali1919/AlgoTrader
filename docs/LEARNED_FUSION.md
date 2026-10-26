# Learned technical/fundamental probability fusion

## Behavior

`LearnedEnsembleTrainer` fits a native ML.NET multiclass maximum-entropy model on **out-of-training base-engine probabilities**. It learns a matrix of continuous coefficients and a class intercept vector. It does not search an arithmetic mixture weight and does not manually assign profitability/growth/valuation percentages.

For K ordered target classes, inputs are 2 × (K − 1) log-probability ratios: each technical/fundamental class probability relative to that engine's final class. Probability flooring keeps observed zero probabilities finite. Mean/variance normalization is fitted only on the purged meta-training partition. Class logits are learned linear functions of these standardized inputs; softmax yields an ordered distribution. A scalar temperature is fitted later on a separate chronological calibration tail.

The native coefficients, intercepts, feature names, temperature and full serialized pipeline are saved. Coefficients refer to **standardized log ratios**, not raw ROE/ROIC or causal feature importance. They are fixed for a fitted artifact and change on retraining. A general `QualityScore = 85` is not a target of this classifier.

The fundamental classifier continues to learn its own feature coefficients. The new meta-model learns how the base engines' outputs relate to the same future-return target. LightGBM is not introduced as a new meta-trainer in this increment; the regularized logistic learner matches the deliberately small research corpus.

## Chronological controls

- Every input distribution validates target, ordered classes, horizon, currency, symbol, decision and base-model knowledge time. Base knowledge must precede that prediction's decision.
- Only explicitly declared development issuers can enter meta-training. External-asset outcomes are never supplied to fitting or calibration.
- Each outer fold pools eligible OOF selection rows from that fold and previous folds. Duplicate asset/dates choose the latest eligible producer, with deterministic model-ID ties; realized accuracy is never used for this choice. Conflicting labels fail closed.
- The last 25% of distinct OOF decision dates is the default independent calibration tail. Training labels reaching that tail are purged. All calibration labels must mature before the outer test begins.
- Coefficient estimation requires all target classes at the configured minimum support. Scalar calibration requires at least two observed classes and declared row/date support; counts are archived. Absent-class conditional calibration remains unvalidated.
- Training objectives weight each date equally across its assets. Seeds and regularization are frozen before comparison.
- Insufficient support explicitly serves technical-only probabilities; it does not fabricate an untrained meta-model. The arithmetic-grid result remains a separate comparator.

Archived base test probabilities are replayed natively before the learned study. OOF training probabilities are also regenerated from retained base models/features/prices and checked with producer metadata and label identities. Arbitrarily edited JSON forecasts cannot silently become meta-training evidence.

## Interfaces and configuration

Public components in `AlgoTrader.Ensemble.ML`:

- `LearnedEnsembleTrainer.Train(rows, options, outerTestStart, developmentSymbols)`
- `LearnedEnsemblePredictor.Predict(model, technicalSignal, fundamentalSignal)`
- `LearnedEnsembleFeatures` and `LearnedOofHistory`
- `LearnedEnsembleModel`, including coefficient/support/provenance metadata

The ensemble project adds `Microsoft.ML` 4.0.2, the same package version already used by the base engines. No new SQL/provider dependency is added to the learner.

Default settings: L2=0.1, L1=0, 200 maximum iterations, one native trainer thread, seed 1919, minimum 10 training rows in each class, 60 training dates, 60 calibration rows, 40 calibration dates, probability floor 1e-12. All are explicit in `LearnedEnsembleOptions`; no outer-test search selects them.

Enable automatic learned fusion after a normal fundamental campaign by setting `LearnedFusion` to an options object in its request. Omission preserves legacy campaign output for compatibility. The new result is written under `learned-fusion/`; grid output stays separately available for comparison.

Alternatively reuse an existing retained fundamental study:

```sh
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- learned-fusion /absolute/base-study options.json /absolute/new-learned-study
python scripts/analyze-learned-fusion.py /absolute/new-learned-study
```

`options.json` can contain:

```json
{
  "L2": 0.1,
  "MaximumIterations": 200,
  "MinimumClassSupport": 10,
  "MinimumTrainingDates": 60,
  "MinimumCalibrationRows": 60,
  "MinimumCalibrationDates": 40,
  "CalibrationFraction": 0.25,
  "ProbabilityFloor": 1e-12,
  "Seed": 1919
}
```

The retained base plan's market-file path must remain valid. For relocation, create a new base study from a relocated request with the same retained market/source bytes; archived plans are not silently rewritten. The base replay separately accepts an explicit price-file path.

Outputs: frozen plan and input hashes, per-fold meta-inputs, native model JSON, readable `coefficients.json`, support/fallback statuses, technical/fundamental/grid/learned probabilities, paired summaries, replay evidence and independently recomputed analysis.

## Executed retrospective comparison, 26 October 2026

The price corpus, base-engine predictions, targets and test rows are unchanged from the preceding fundamental study. The learner uses only development OOF history; new learned options were frozen before its outer comparisons. This reuses inspected historical data and is not a prospective holdout.

Positive gain means lower loss. Scores average assets within each decision date. Unsupported meta rows serve the technical control and remain visible in the denominator.

| Profile / horizon / cohort | Test rows | Learned rows | Log-loss gain vs Technical | Brier gain vs Technical | Log-loss gain vs grid |
|---|---:|---:|---:|---:|---:|
| Corporate / medium / AAPL + XOM | 1,250 | 1,250 | +6.756% | +6.533% | +1.686% |
| Corporate / short / AAPL + XOM | 1,502 | 1,502 | −0.293% | −0.240% | −0.347% |
| Macro / medium / development ETFs | 1,719 | 1,347 | +1.039% | +1.043% | +2.449% |
| Macro / medium / external ETFs | 1,146 | 898 | −3.442% | +0.483% | −1.241% |
| Macro / short / development ETFs | 2,097 | 2,097 | −1.939% | −1.053% | −1.139% |
| Macro / short / external ETFs | 1,398 | 1,398 | −1.510% | −1.174% | −2.461% |

There are 21 fitted meta-models, 8,492 learned forecasts and 620 explicit support fallbacks across 9,112 paired test rows. Native persisted-pipeline replays had maximum probability error zero. Independent Python calculations reproduce the C# scores.

Corporate medium improves on both issuers and all five eligible half-year folds relative to Technical. That finding does not establish transfer to unseen issuers. Declared horizon-sized block support is insufficient for medium-horizon intervals. Corporate short and ETF results do not support universal replacement of the technical control. Long horizons remain unsupported by the underlying base study.

## Verification and boundaries

TDD receipts cover native coefficient fitting, serialization/reopening, in-sample/future/external/duplicate rejection, chronological purging, zero probabilities, support fallback and overlapping-history resolution. Permuting calibration labels leaves the learned coefficient matrix and intercepts exactly unchanged. Final separate-assembly runs passed 40 fundamental/ensemble tests and 62 unchanged technical tests. Twelve assemblies compiled with Roslyn/.NET 8 with warnings treated as errors.

Standard solution build and VSTest were attempted again; the environment still fails in `System.Diagnostics.Process` during SDK startup. Full repository CI and global/changed-source 80% coverage remain unverified and unchanged. This increment does not complete the previously outstanding production API/host integration, shared feature-store readback or portfolio simulation. This implementation is published for draft review. Full CI and coverage must pass before merge; no model promotion or live deployment was performed.
