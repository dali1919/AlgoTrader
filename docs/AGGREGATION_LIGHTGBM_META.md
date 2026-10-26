# LightGBM meta-model in the Aggregation agent

## Responsibility and delivered scope

The Aggregation module now owns a separate, opt-in forecasting path. `MetaAggregationRunner` loads a promoted meta-model and immutable producer feature snapshot through `IMlResearchStore`, invokes native ML.NET LightGBM inference, and returns ordered future-return probabilities with model/input provenance. `HostServiceRegistration` wires it into the actual Analysis API composition and the aggregation perimeter database. The existing deterministic intensity/risk aggregation remains available through its original API and contract.

`Aggregation` retains provider/ML-independent contracts and orchestration. `AlgoTrader.Aggregation.ML` implements its injected forecasting service, keeping the original specialization isolation rule intact. `AlgoTrader.Ensemble.ML` implements feature contracts, native training, independent temperature calibration, model serialization, validation and inference. `AlgoTrader.Fundamental.Research` owns chronological replay/comparison. The agent does not fit models during an HTTP request, activate candidates automatically, or treat a stress score as a return probability.

LightGBM learns decision trees and nonlinear interactions, rather than manually assigned coefficients or a hand-written rule saying that VIX always makes one expert dominant. A fitted tree structure stays fixed until retraining; its response depends on the input context.

## Relationship to the supplied target architecture

| Target component | This increment |
|---|---|
| Technical score/distribution | Consume the existing producer's full ordered probability distribution; avoid discarding information in an arbitrary 0–100 compression |
| Fundamental score/distribution | Consume its full distribution and preserve its declared target/horizon, including a distinct 12/24-month profile when one is genuinely available |
| Macro and sentiment scores | Configurable numeric context features with units, availability, actual observation time and source identity; predictive scores can bind `SourceTargetId` and `SourceHorizonSessions` |
| VIX, inflation, interest rate, credit spread | Same dated numeric context contract; no missing series is fabricated |
| Asset class | Explicit one-hot Equity/ETF/Bond/Commodity/Index; an unseen training asset class uses an explicit fallback or withholds an incompatible target |
| Market regime | Configurable categorical flags, including concurrent tags such as HighInflation and RateHike; no artificial ordinal regime numbering |
| Short/medium/long predictions | A separate trained/registered target per horizon, served through the batch API; unsupported horizons remain unavailable |
| All base engines converted to LightGBM | Not performed by this aggregator increment. The existing fundamental learner remains its validated logistic implementation |
| HMM, FinBERT, full long-horizon/valuation feature expansion | Future upstream work; these models and data histories are not invented here |

The backend has been integrated and exercised with persisted signals. It does not add automatic live Technical/Fundamental/Macro/News producer execution. Producers or research importers must stage their qualified outputs as feature snapshots. Context DTO declarations alone are not cryptographic proof of genuinely OOF predictions; the retained-campaign reader additionally regenerates and verifies native base predictions before training.

## Expert horizons and output target

By default the technical and fundamental distributions must share target, horizon, currency, class order, instrument and decision cutoff. Existing same-target research remains compatible.

For the supplied heterogeneous architecture, configure `TechnicalTarget`, `FundamentalTarget` and `OutputTarget` explicitly in `LightGbmMetaOptions`. Each target includes its real ID, session horizon, currency and ordered classes. For example, a 21-session Technical expert and a 252-session Fundamental expert can be features of a distinct 63-session output model. Different expert class counts are supported.

The training row's label belongs to **OutputTarget**, not automatically to either expert. Build labels from the final output protocol's actual forward returns, costs and boundaries. Never relabel a 12-month probability as a 3-month probability. The retained base-campaign comparison rejects reinterpretation of its labels as a different output target.

If the Fundamental expert is unavailable, Technical-only fallback is permitted only when the Technical target exactly matches the output target. Otherwise the forecast is withheld. The same rule applies to unsupported asset classes. Both input profiles are returned in the forecast metadata.

## Context and temporal controls

Configure only qualified context features. Each numeric definition binds a name, unit and maximum age in days. Predictive context can additionally bind an exact source target/horizon pair. Each observation retains its source ID, publication/availability and actual observation time. Category definitions bind an explicit vocabulary and freshness limit; multiple category tags can coexist.

Every feature has an availability flag. Missing numeric values use a zero storage placeholder **plus a separate zero presence mask**; that is not an observed neutral value. The model artifact records training observation counts for configured context. A configured feature without sufficient fitting support blocks that model; it is not silently removed. Returned `ContextFeatures` and `MissingContext` expose the profile actually used.

`ContextKnowledgeMode` defaults to `StrictObservedAsOf`: publication and observation must be known by the decision cutoff. `HistoricalReconstruction` explicitly allows a later actual capture of historically published context, never future publication, and requires a recording time no earlier than actual observation. The mode is bound into the schema/model identity. The live Aggregation runner rejects historical-context models unless `AllowHistoricalContextModels` is explicitly enabled for research. Retrospective reconstruction does not become strict historical observation evidence.

The context knowledge policy applies to the additional context feed; it does not reclassify the base experts' own historical data qualification. The executed base corporate campaign retains its explicit HistoricalReconstruction status.

OOF meta-training uses declared development issuers only, unique instrument/decision rows and mature labels strictly before outer testing. A chronological tail calibrates temperature independently. Fitting labels reaching that tail are purged. Date weights prevent an issuer-rich date from dominating the objective. Class, date and calibration support remain explicit. Permuting calibration labels leaves native tree predictions unchanged.

## Configuration and API

Both switches are needed in the actual host:

```json
{
  "Agents": {
    "Aggregation": {
      "Enabled": true,
      "ML": {
        "Enabled": true,
        "MaximumSnapshotAgeDays": 1,
        "AllowHistoricalContextModels": false
      }
    }
  }
}
```

Defaults keep the ML path disabled. No model is promoted by enabling it.

- `GET /api/agents/aggregation/ml/configuration`
- `POST /api/agents/aggregation/ml/run` with `TargetId` and `SnapshotId`
- `POST /api/agents/aggregation/ml/run-batch` with the instrument and distinct named target/horizon/snapshot bindings

Example batch shape; replace placeholders with real protocol and snapshot identities:

```json
{
  "Symbol": "AAPL",
  "Horizons": [
    { "Name": "Short", "HorizonSessions": 21, "TargetId": "qualified-short-target", "SnapshotId": "short-snapshot-id" },
    { "Name": "Medium", "HorizonSessions": 63, "TargetId": "qualified-medium-target", "SnapshotId": "medium-snapshot-id" },
    { "Name": "Long", "HorizonSessions": 252, "TargetId": "qualified-long-target", "SnapshotId": "long-snapshot-id" }
  ]
}
```

Successful horizons must preserve their instrument, declared horizon and a shared feature cutoff. Missing/unpromoted models produce `Unavailable` with a reason and no fabricated probabilities. A forecast includes ordered probabilities, `FutureTrend` (maximum-probability class), `Confidence` (that class probability), actual session horizon, expert profiles, context availability, knowledge mode, model/artifact/snapshot IDs, input hash, feature cutoff and actual issue time. These are research probabilities, not a portfolio order or an expected-return estimate.

The native pipeline is frozen and cached by immutable artifact identity. The runner rereads the registry lease before returning, bounds the cache, rejects stale/unavailable snapshots and retains the existing CAS promotion/rollback rules. Forecast responses are auditable but this increment does not add a new persistent forecast-result ledger or portfolio execution.

## Research and operator commands

Run from the repository root using `tools/AlgoTrader.Fundamental.ML.Runner`:

```sh
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- meta-study /absolute/base-study options.json asset-classes.json context-snapshots.json /absolute/new-output

dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- meta-train qualified-meta-rows.json options.json outer-test-start-utc development-symbols.json /absolute/new-model.json

dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- meta-stage /absolute/model.json /absolute/aggregation.db

dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- meta-input qualified-producer-input.json options.json /absolute/aggregation.db

dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- meta-promote approved-paired-decision.json /absolute/aggregation.db
```

`meta-train` creates a new output file and refuses overwrite. `meta-study` requires a new directory, replays the retained base campaign, regenerates OOF signals against native artifacts/features/prices, and writes input/model/prediction/score evidence. Its `asset-classes.json` maps every declared symbol explicitly. Context snapshots contain Symbol, DecisionAt, numeric Values and optional categorical Categories. An empty context array declares that no additional context history was used.

`meta-stage` only stages a candidate. The separate promotion command requires an explicit approved paired research decision satisfying existing registry constraints; synthetic test approvals are not real-world validation evidence. The configured database must match `Persistence:Aggregation:DatabasePath`. No new database/provider implementation is introduced.

The protocol examples under `research/aggregation-lightgbm` show the contextual and mixed-horizon schemas. Their target IDs and dates are placeholders, not qualified models or captured market observations.

## Executed comparison and limitations

The frozen first comparison reuses the 63-session corporate campaign, its exact same development issuers AAPL/XOM, 10 covered external issuers and five supported folds. No numeric context or regimes were supplied: those histories are not available as qualified producer predictions in this retained campaign. VIX gating is verified separately on synthetic data as a mechanical interaction test.

Positive gains below mean reduced error:

| Cohort | Paired rows | LightGBM log-loss gain vs Technical | Brier gain vs Technical | Log-loss gain vs prior logistic fusion |
|---|---:|---:|---:|---:|
| Development | 1,250 | +4.891% | +4.614% | -2.000% |
| External | 6,250 | +0.762% | +0.714% | -0.472% |

Independent calculations reproduce C# scores. These results do not justify replacing the preceding logistic meta-model. They do not establish contextual Macro/Sentiment/VIX skill, statistical significance, long-horizon quality or portfolio profitability. NEE/DUK remain in the base campaign's separate Technical coverage-fallback archive, not in this covered-only comparison. The periods and external universe have already been inspected and are not prospective confirmation.

Native tests cover conditional expert selection, save/reopen inference, calibration isolation, future/stale/wrong-unit context, undeclared targets, masked missing data, duplicate/external/in-sample training rejection, distinct expert/output horizons, concurrent regimes and historical-capture policy. An isolated SQLite/DI test covers staging, promotion, immutable readback, freshness and per-horizon unavailability. A real loopback HTTP test covers candidate rejection, promoted prediction, batch output and missing snapshots. Existing Technical and deterministic-aggregation regressions remain required. SDK startup in this environment still prevents ordinary MSBuild/VSTest; actual separate assemblies and the endpoint/test sources are compiled with Roslyn, while complete repository CI and both unchanged 80% coverage gates remain mandatory.

## Macro expert extension

The optional native Macro expert, its point-in-time contract, paired three-expert experiment and limitations are documented in [Macro LightGBM and three-expert aggregation](MACRO_LIGHTGBM_THREE_EXPERTS.md). News/Sentiment remains outside this increment.
