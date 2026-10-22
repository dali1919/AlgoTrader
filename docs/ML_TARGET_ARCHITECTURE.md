# ML target architecture and implemented research lifecycle

The [multiclass extension](TECHNICAL_MULTICLASS_FORECASTS.md) adds independent ordered-return distributions and simultaneous inference for configurable horizons. Defaults are five classes at5/63/252 sessions; class names/counts, thresholds, feature selection, fitting/calibration settings and fold/algorithm selection are configurable. Its candidate manifests remain separate from the binary registry and promotion rule described below.

The technical engine now consumes fifty unweighted, causally computed inputs. A real ML.NET LightGBM classifier learns their relationships to an explicit future target; regularized logistic regression remains the declared comparator. Descriptive market context is computed separately and never fed back as a hand-weighted intermediate score.

## Boundaries

```mermaid
flowchart TD
    A["Qualified daily OHLC and optional volume"] --> B["Causal feature computation"]
    B --> C["Immutable feature store"]
    C --> D["LightGBM and logistic regression"]
    B --> E["Descriptive market context"]
    D --> F["Independent past calibration"]
    F --> G["Out-of-sample validation"]
    G --> H["Candidate and research-current registry"]
    H --> I["Target probability and technical score"]
    E --> I
```

| Project | Responsibility | Dependencies |
|---|---|---|
| `AlgoTrader.MachineLearning.Contracts` | Shared target identity, immutable snapshots/artifacts, persistence port, out-of-sample meta-input contracts, validation and cadence policies | .NET only; no SQL or ML.NET |
| `AlgoTrader.Technical.Features` | Fifty indicators/features, qualified-volume mask, input-prefix hashes and descriptive market context | .NET only; no labels, SQL or ML.NET |
| `AlgoTrader.Technical.ML` | Target construction, purged train/calibration/test partitions, native trainers, predictions, research pipeline and optional hosted worker | Contracts, features, ML.NET/LightGBM |
| `AlgoTrader.Persistence.MachineLearning.Sqlite` | Separate ML database, immutable features/models, registry, transactions and lifecycle journal | Contracts and SQLite adapter |
| `AlgoTrader.Technical.ML.Runner` | Offline campaign and executable pipeline composition | ML and selected persistence adapter |

The persistence port is injectable. SQL stays outside the feature/model contracts; the ML database is a separate path from Risk, Equity, Macro and News databases. Registry scope can include the target ID, so five-session direction and 63-session outperformance do not replace each other's current models. The CLI selects this target scope explicitly.

## Inputs and fifty-feature schema

`TechnicalMlSeries` declares symbol, currency (USD by default), `PriceConvention=SplitAdjustedOHLCNoDividends` and ordered finalized bars. Bars have UTC availability and session identity, coherent positive OHLC, optional volume and `VolumeQualified`. This module does not certify or adjust a vendor feed. Provider captures reconstructed today remain current-vintage historical reconstruction.

The ordered schema is `technical-unweighted-50-v2`:

1. Relative SMA20/50/200 gaps, SMA50 ten-session slope, RSI14, relative MACD and histogram, ATR14/close, ADX14, returns5/20/60, sample volatility20 and Bollinger width20 (the original fourteen positions).
2. Returns1/10/40/120, SMA5/10/100 gaps, SMA20 five-session slope, SMA200 twenty-session slope, RSI7/28, ATR7/28 relative to close, volatility5/60 and downside volatility20.
3. Bollinger position20, stochastic K14, Donchian high/low20 gaps, relative range/body/upper/lower wick, overnight gap, close drawdown60, low60/high120/low120 gaps and signed efficiency20.
4. Volume ratios20/60, signed volume participation20, volume/return correlation20, qualified-volume availability and close location in the current range.

Features start at index219. RSI/ATR use Wilder seeds over actual variations, EMA uses SMA seeds, and all windows end at the decision bar. Features contain neither labels nor forward returns. Ratios normalize units without combining indicators into a manually weighted prediction. Logistic normalization is fitted on training data only; LightGBM consumes the unweighted feature vector.

Volume features are enabled only when all required trailing60 observations are qualified with positive window totals. Otherwise positions44..47 are zero placeholders and position48 is zero; qualified observations carry position48=1. This explicit mask distinguishes missing participation data from an observed zero signal. No volume history is invented or purchased. Constant OHLC/volume windows have finite explicitly defined outputs.

The prefix hash includes only raw bars observed through that feature decision; later perturbations do not change earlier features or prefix identities. `MlFeatureSnapshot.Id` binds engine, symbol, decision, schema, prefix hash and values. The first actual `RecordedAt` is retained on idempotent re-insertion. Reads with an earlier knowledge cutoff return no snapshot. Historical decisions are not relabelled as actual past capture times.

## Targets and output semantics

`MlTargetDefinition` binds target kind, horizon, threshold, benchmark, both cost assumptions, currency and price convention. Its ID excludes model features and random seeds, allowing other engines to learn the same economic target with different inputs. Artifacts separately bind ordered feature schema and model parameters.

| Objective | Explicit protocol | Outcome |
|---|---|---|
| Five-session direction | AbsoluteNetReturn, horizon5, threshold0; costs declared | Net price return is strictly positive |
| Legacy three-month absolute objective | AbsoluteNetReturn, horizon63, threshold.05 | Net price return exceeds5% |
| Target architecture's three-month relative objective | BenchmarkExcessReturn, horizon63, threshold0, explicit benchmark | Asset net price return minus benchmark net price return is strictly positive |

Entry is the next session open; exit is the close at decision index+horizon. The benchmark uses the asset's exact entry and exit session dates, the same currency and same price convention. Missing benchmark endpoints yield a null label, not a shifted or forward-filled outcome. Label availability is the later endpoint availability. Prices exclude dividends; relative price return is not total-return alpha. The multiplicative cost haircut is an explicit simplified assumption, not a full execution/market-impact simulation.

`Probability` estimates the named target. `TechnicalScore=100*Probability` is its percentage scale, not a general directional score or validated confidence. The complement of a threshold/outperformance event need not mean a price decline. `Trend`, `Momentum`, `Volatility`, nullable `Volume`, and `Structure` summarize current conditions with simple formulas. `Kind=DescriptiveContextNotModelAttribution` prevents them being presented as the actual LightGBM contributions. SHAP or another audited model-attribution implementation is not claimed.

New fifty-feature models reject old fourteen-feature artifacts through the existing ordered-schema integrity check. Replay of those artifacts remains available at their original source revision; no silent padding or artifact migration occurs.

## Training, validation and registry

Training labels must mature strictly before calibration begins, calibration labels strictly before test begins, across all assets. Test outcomes must be mature at the evaluation cutoff. Labels remain in separately archived campaign inputs/datasets, never in feature snapshots. The independently fitted sigmoid calibrator retains convergence diagnostics. Serialized pipelines/calibrators are reopened and hash-checked before scoring.

The pipeline reopens and verifies materialized feature snapshots from the injected store before supplying those exact vectors to fitting and evaluation; labels are constructed separately from qualified prices. The executable pipeline persists a new `output.plan.json` **before** feature materialization or fitting. It binds the complete request, feature schema, fixed LightGBM challenger and promotion policy. Both LightGBM and logistic results are retained; their outer-test ranking does not choose the challenger. Support and comparison settings are fixed before the run.

Each candidate must pass a paired holdout Brier comparison against mature per-asset training frequencies and, when present, the exact current model. The bootstrap samples circular blocks of decision sessions while retaining all assets within a session. Default policy requires at least200 rows,60 distinct sessions, two assets, positive lower95% improvement bounds versus both references,20-session blocks and2,000 replicates. These are **research promotion gates**, not predictive certification or a multiple-hypothesis-adjusted claim. Numerical defaults are explicit configurable policy, not optimized on a confirmation set.

The registry retains current, previous and candidate IDs, a monotone staging timestamp and an append-only lifecycle journal. Models/features are immutable; JSON payloads and content identities are verified on read. Promotion and rollback are SQLite transactions with exact current/candidate leases. A rejected or target/schema/time-incomparable candidate cannot replace current. Changing target requires a separate registry scope or an explicit new experiment. Registry hashes detect accidental corruption, not an adversary able to rewrite artifacts and recompute hashes.

The final fold is the declared promotion holdout for the issued model. It is never used for its training or calibration. Repeated research on an inspected corpus remains development; prospective confirmation requires a separately frozen new experiment. Refitting a model after seeing its holdout produces a new artifact needing its own validation. Neither a good synthetic fit nor research-current status grants trading authority. `PredictiveValidation=NotEstablished` remains explicit.

## Execute and automate

Ordinary purged model comparison:

```sh
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- campaign.json new-campaign-directory
```

Feature storage, comparison and candidate lifecycle with a separate ML database:

```sh
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- --pipeline campaign.json new-pipeline-directory /absolute/path/ml-research.db
```

For a relative campaign, use these protocol fields and supply a complete qualified `Benchmark` series:

```json
{
  "HorizonSessions": 63,
  "TargetReturn": 0,
  "RoundTripCostBps": 20,
  "TargetKind": "BenchmarkExcessReturn",
  "BenchmarkSymbol": "SPY",
  "BenchmarkCostBps": 0,
  "Currency": "USD",
  "Seed": 1919
}
```

`TechnicalMlPipeline` reads only bars available by the declared evaluation cutoff and stores features with the actual current recording timestamp. A candidate is staged after the campaign; promotion evidence and pipeline status are archived. `MlRetrainingSchedule` allows a new attempt after one calendar month; earlier repeated calls return `NotDue` without starting another training campaign. Existing plans and output directories are not overwritten. Training failures do not activate a candidate.

`AddTechnicalMachineLearning()` registers the trainer, predictor, analysis service and pipeline. Register `IMlResearchStore` explicitly, e.g. a `SqliteMlResearchStore` using the chosen database and target scope. `AddTechnicalMlWorker<TSource>()` optionally registers a cancellable hosted worker; `TSource : ITechnicalMlJobSource` supplies newly qualified campaign data and a fresh output path. Its default daily polling is separate from the pipeline's monthly retraining guard. Worker failures are logged and current remains authoritative. No hosted worker, polling, external data download or automatic service deployment is activated by default; no qualified-data source is fabricated by the module.

## Generalization to other engines

`MlEngineSignal` carries engine/model IDs, common target, horizon, currency, decision time, model knowledge-through, probability and OutOfSample/Prospective origin. `MlMetaFeatures.Assemble` requires exactly every declared engine in a fixed order and rejects missing, duplicate, in-sample, future, stale-decision or incompatible signals. It never substitutes missing macro/fundamental/sentiment information with neutral scores.

Technical processing and shared infrastructure are implemented. Fundamental, Macro and Sentiment trainers and the learned investment meta-model are **not** implemented by this technical increment: they need their own qualified point-in-time features, targets and out-of-sample base-model outputs. The shared contracts define their integration boundary. Training a meta-model on base-model in-sample predictions is explicitly prohibited. The current ten-asset/free-provider research basket is not expanded to the screenshots' illustrative500-stock universe, and no training-time estimate for millions of rows is asserted.

## Verification

NUnit covers known return/benchmark arithmetic, exact endpoint matching, preserved legacy indicator references, future-feature/prefix perturbation, price rescaling, optional-volume semantics, flat windows, target identities, real ML.NET native trainers and calibration, serialized model integrity, actual isolated SQLite persistence/reopen, first capture time, rejected/approved promotions, leases, rollback, monthly cadence, incompatible meta inputs, a complete relative OHLC pipeline, and hosted-worker startup/cancellation. Full solution builds, ordinary test discovery and unchanged80% global/changed-source coverage gates remain required. Local receipts and source-bound CI results are reported in the PR; no real-market predictive superiority is claimed.
