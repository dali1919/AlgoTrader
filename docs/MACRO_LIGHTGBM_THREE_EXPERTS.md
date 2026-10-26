# Macro LightGBM and three-expert aggregation

## Delivered behavior

`AlgoTrader.Macro.ML` is a provider-independent .NET 8 / ML.NET 4.0.2 LightGBM multiclass engine. The deterministic `AlgoTrader.Macro` agent is unchanged. The native ML assembly references Domain and MachineLearning.Contracts only; it does not depend on Technical, Fundamental, Ensemble, a SQL provider or a host.

The first qualified feature profile uses monthly US FEDFUNDS, CPIAUCSL and UNRATE vintages. It produces Fed funds level/change over three months, CPI year-on-year inflation/change in that inflation over three months, and unemployment level/change over three months. Rates and unemployment retain the FRED percent scale; inflation is a fraction. Each value has an explicit presence flag. The default maximum observation age is 100 calendar days. VIX, GDP, credit spreads and yield curves have not been fabricated or added without retained histories.

Features select the latest version available strictly before the decision. StrictObservedAsOf additionally requires actual capture before the decision. HistoricalReconstruction permits a later actual capture, preserves its time, and uses only vintages already available at the decision. Both knowledge policy and freshness settings are schema-bound. Conflicting latest vintages fail explicitly. Missing/stale features cannot produce a Macro prediction.

The Macro output is a full ordered class probability distribution for an explicitly declared future USD asset-return target. It is not a recession label or a fabricated score. The executed study predicts the same 63-session equity return target as Technical/Fundamental: next-session open to horizon close, 20 bps round-trip costs, split-adjusted prices without dividends, thresholds -5% and +5% and the retained upper-inclusive boundary rule. External issuers never supply fitting/calibration labels.

## Training and stacking

Fitting and calibration partitions are chronological, split on unique dates. Fitting labels reaching the calibration boundary are purged; every label must mature strictly before the outer-test cutoff. Native LightGBM receives inverse-assets-per-date weights. A separate weighted temperature fit uses calibration only. Numeric class key ordering is frozen. Native pipelines, hashes, counts, source versions, development symbols and calibration knowledge are archived; reopened pipelines perform inference.

`LightGbmMetaInput.Macro` and `LightGbmMetaOptions.MacroTarget` opt the existing aggregator into three experts. The third expert keeps its own target/horizon/classes and must share the decision, symbol and currency. Its probabilities and presence flag are appended before extra context. A configured model requires genuine OOF Macro probabilities during training. Missing Macro at inference withholds the three-expert forecast. Existing two-expert models keep their original feature schema and JSON identity when Macro is absent.

Macro historical knowledge mode is declared on both the input and model options and contributes to the aggregate schema. The existing Aggregation historical-model opt-in also gates historical Macro models. The HTTP response now exposes MacroTarget and MacroKnowledgeMode. Existing model registry promotion and provenance rules remain in force.

## Controlled experiment

Frozen inputs are in `research/macro-lightgbm/`. `MacroMetaComparisonStudy` first replays the native Technical/Fundamental source campaign and verifies its retained OOF rows. Macro refits at January/July boundaries for OOF predictions. Its fitting and calibration labels always precede that boundary. The outer fold's Macro model is frozen before its test; no test-period retraining occurs. Models use only development issuers AAPL/XOM. The paired external cohort contains ten covered issuers in different sectors; NEE/DUK remain outside paired corporate coverage as in the source campaign.

Both two-expert and three-expert meta-models fit on the same Macro-covered OOF observations. Missing Macro dates remain in the results with an unavailable reason and no three-expert probabilities. Head-to-head metrics use identical covered dates/assets and average assets within each date first. This controls issuer duplication and missingness; it does not establish portfolio profitability or independent statistical observations.

Results on the retained 2024H1–2026H1 medium-term campaign:

| Cohort / model | Covered rows | Log loss | Brier | Accuracy |
| --- | ---: | ---: | ---: | ---: |
| Development / Technical | 1,146 | 1.158360 | 0.700759 | 31.68% |
| Development / two experts | 1,146 | 1.095894 | 0.664712 | 36.47% |
| Development / three experts | 1,146 | 1.097969 | 0.666202 | 38.39% |
| External / Technical | 5,730 | 1.108403 | 0.672426 | 36.89% |
| External / Fundamental | 5,730 | 1.094552 | 0.663653 | 38.50% |
| External / Macro | 5,730 | 1.103195 | 0.669836 | 31.31% |
| External / two experts | 5,730 | 1.099205 | 0.667075 | 34.92% |
| External / three experts | 5,730 | 1.097554 | 0.665965 | 35.11% |

External three-expert log loss improves 0.1502% versus two experts and 0.9788% versus Technical. Brier improves 0.1665% versus two experts. Development log loss deteriorates 0.1893% versus two experts. Fundamental alone remains better than all three on the external cohort.

Macro covers 91.68% of the existing paired population: 104/1,250 development and 520/6,250 external observations are unavailable. Missing/stale observations occur in November/December 2025 and March/April 2026; these are not silently imputed. Coverage is conditional on the earlier corporate coverage and is not coverage of all 14 registered issuers.

The independent Python analyzer exactly reproduces native date-weighted metrics. A fixed-seed 2,000-replicate circular within-fold bootstrap using 63-session date blocks gives a 95% interval of approximately [-0.00072, +0.00412] for external mean NLL improvement versus two experts. Zero is included. Only five outer folds and a small development universe are available; bootstrap intervals are descriptive, not a promotion certificate.

**Decision: retain the implementation as an inactive research candidate. Incremental predictive superiority is not established.** This is HistoricalReconstruction, not evidence of historical live capture. News/Sentiment remains outside scope. No HMM, trading execution, automatic promotion or automatic live producer orchestration is introduced. Live mode still consumes qualified persisted aggregate snapshots; this increment adds a Macro engine/CLI and genuine native research integration, not a scheduler executing all agents automatically.

## Reproduction

Use the existing Fundamental ML runner (`dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- ...`):

```text
macro-features vintages.json macro-options.json SYMBOL decision-cutoff features.json
macro-train rows.json macro-options.json outer-cutoff development-symbols.json model.json
macro-predict model.json features.json macro-signal.json
macro-stage model.json isolated-research.db
macro-meta-study base-corporate-study vintages.json macro-options.json meta-options.json assets.json new-output
```

Model, feature, signal and study exports require fresh paths. Supply retained `NativeMacroVintage[]` with actual capture times; do not substitute today's revised time series for historical vintages. Staging creates a candidate; it does not activate it. For the aggregator, supply the saved Macro signal in `LightGbmMetaInput.Macro`, declare MacroTarget and the matching MacroKnowledgeMode, then use existing meta-train/meta-input/meta-stage and approved registry promotion flows.

```bash
python scripts/analyze-macro-meta.py new-output new-independent-analysis.json
```

The real retained Macro corpus was adapted from the existing ALFRED source facts without changing values, vintage availability or actual observed timestamps. Evidence archives include the converted vintages and hashes; the repository contains the frozen experiment options and analysis code, not the raw research corpus.

## Verification

TDD first failed to compile because the Macro engine and third-expert input were absent. Tests then passed for native fit/reopen, future revision exclusion, knowledge-policy isolation, conflicts, stale data, external/immature/duplicate labels, class support, invalid artifacts, actual SQLite staging without activation, third-expert target/mask checks, and a full synthetic native T/F/M campaign including missing Macro dates. Real loopback HTTP/SQLite tests exercise both two- and three-expert inference. Existing Technical regression tests remain unchanged.

The local native source compiler compiled the 20-project dependency closure with nullable checking and warnings as errors. The standard dotnet solution build is also attempted; the sandbox CLI can fail at Process.StartTime and the local checkout contains only a materialized repository subset. Full solution Release/Debug builds and blocking global/changed-source coverage must therefore be verified by repository CI. The 80% gates are unchanged.

## Expanded historical learning

The follow-up experiment expands development to twelve issuers and the declared observation start to 2006, with a separate indicator warm-up, historical OOF preparation and new external issuers. Its coverage rules and frozen protocol are documented in [Expanded learning beginning in 2006](EXPANDED_LEARNING_2006.md).
