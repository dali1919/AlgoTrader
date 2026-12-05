# Complete-v2 three-way walk-forward study

This opt-in historical research runner compares freshly fitted Technical, Fundamental and Combined LightGBM models at the native Medium63 and Long252 targets. It does not promote a model or upgrade numerical coverage into global security certification. The private study protocol records the requested panel and all data/identity/event limitations before fitting.

All variants use exactly the same fitting, calibration and forecast decisions. Corporate inputs require a homogeneous complete profile: nine finite `Corporate-Compact-v2` ratios with source-bound v2 debt proof, or eight finite `Corporate-NonDebt-P8-v1` ratios excluding debt. Missing selected values are never imputed. Corporate clipping bounds are learned on fitting rows only and retain the exact eight- or nine-column width. Technical vectors retain the native50 schema with unqualified volume coordinates44–48 fixed at zero. Combined concatenates the same technical coordinates with the declared corporate schema. Models and clipping bounds from a different width cannot be reused.

Quarterly expanding fitting is purged strictly before a separate two-year calibration interval, which is purged strictly before each test quarter. Both fitting and calibration require at least ten observations in every native class. Refused quarters remain explicit. Every eligible contemporaneous decision receives a forecast, including decisions with no mature or event-safe outcome. Only genuinely mature labels enter fitting, calibration and scoring. Temporary inference-only placeholder label fields passed to the generic predictor are never exported as observed outcomes or admitted into training.

The first evaluated quarter at each horizon must reproduce a separately fitted native technical model to probability tolerance1e-12. Models are serialized and reloaded before prediction. Registration, exact membership hashes, clipping bounds, model identities, temperatures, refusals and predictions are retained in the private dossier. Numerical input checks are not a historical security-master audit.

## Run

```bash
dotnet build research/scope37-study/Runner/ScopeStudy.Runner.csproj -c Release --warnaserror
dotnet run --project research/scope37-study/Tests/ScopeStudy.Tests.csproj -c Release -- --result=study-tests.xml
dotnet research/scope37-study/Runner/bin/Release/net8.0/ScopeStudy.Runner.dll features source-segments.json new-features.jsonl
dotnet research/scope37-study/Runner/bin/Release/net8.0/ScopeStudy.Runner.dll study Medium rows-Medium.jsonl new-output frozen-lock.json
```

Repeat the final command with Long and its own inputs/output. The dossier's launcher checks protocol, input and source bindings before any fit. Output directories must be new. Source segments reset feature preparation at gaps and declared event boundaries; labels never cross those boundaries. This conservative treatment cannot establish exhaustive corporate-event completeness or dividend-adjusted returns.

Eight NUnit controls cover v1/v2 rejection, incomplete/nonfinite ratios, unqualified volume activation, duplicate decisions, future label chronology, missing provenance and fitting-only clipping. TDD evidence:5/6 admission controls failed before correction;2 additional transform controls failed before implementation;8/8 pass. Independent private scoring controls cover date weighting, paired calendar-block uncertainty and portfolio selection without future-target filtering. A missing selected outcome makes its scheduled portfolio cohort unverifiable; it never authorizes replacement selection or invented returns.

## Market-relative Medium63 target

`MediumRelativeSPY` binds native BenchmarkExcessReturn, SPY, 63sessions and equal20bps asset/benchmark roundtrip costs. The five boundaries remain the Medium defaults[-.15,-.05,.05,.15]. The source convention remains split-adjusted OHLC without dividends. This is a price-return comparison, not total-return or sector-neutral alpha.

```bash
dotnet research/scope37-study/Runner/bin/Release/net8.0/ScopeStudy.Runner.dll relative source-segments.json benchmark-series.json original-rows-Medium.jsonl new-relative-rows.jsonl
dotnet research/scope37-study/Runner/bin/Release/net8.0/ScopeStudy.Runner.dll study MediumRelativeSPY new-relative-rows.jsonl new-output new-frozen-lock.json
```

The exporter delegates target calculation to the existing native dataset builder and requires exact original decision, feature, source, accounting and maturity support. Mature relative inputs must retain both finite asset and benchmark return legs and their exact difference. All originally missing outcomes remain missing. Native technical parity remains blocking at the first evaluated relative fold. Legacy absolute target identities remain unchanged; old dossiers retain their own source commit and immutable bindings.

Six additional NUnit controls bring the suite to14. Two new target controls failed before target resolution was added; two leg-consistency controls failed before input validation. Tests include an asset rising5percent while SPY rises10percent: its equally costed native excess return is negative. Historical log-loss numbers for absolute and relative labels are different tasks and must not be compared as evidence of improvement. Ranking and portfolio diagnostics must use identical outcomes/support for any paired comparison against retained absolute-target forecasts.

## Continuous relative-return diagnostic

The `point` mode fits a native LightGBM regression reference on the same Combined59-coordinate inputs and exact historical fitting/test membership. The intervening calibration labels are not used by regression. Tree parameters remain80iterations,7leaves,min10perleaf,rate.05,seed1919,threads1. Corporate clipping is learned on fitting rows only; signed continuous returns are not converted into probabilities or clipped to[0,1].

```bash
dotnet research/scope37-study/Runner/bin/Release/net8.0/ScopeStudy.Runner.dll point rows-MediumRelativeSPY.jsonl original-folds.json new-point-output
```

Models retain the continuous return target identity (distinct from ordered-class target identity), source-derived fitting identity, fitting-only transform and strict knowledge cutoff. They are saved and reloaded before predictions. Five new NUnit controls bring the suite to19: all five failed before implementation, covering boundary leakage, unobserved outcomes, duplicates, signed regression/replay and intact-but-incompatible target rejection. An additional assertion failed before correcting the scalar-versus-ordered target binding. The original classification protocol and model receipts remain unchanged.

Private controlled diagnostics compare classification scores with training-only class-conditional mean-return scores, external fixed linear references and continuous LightGBM predictions. Scalar point scores are evaluated through ranking/portfolio metrics; classification log-loss is not applied to regression outputs. These opt-in diagnostics do not activate production or certify historical sector classifications, exhaustive distributions or investment alpha.

## Debt evidence admission

New complete nine-factor inputs require `debtQualificationPolicy = SEC-BalanceSheet-DisjointDebt-v2` and a 64-hex `debtQualificationSha256` from their freshly replayed fundamental interval. Legacy numerical rows without those fields, and v1 qualification rows, are rejected before fitting. Rebuild and register an eligible cohort under the [shared accounting rule](../../docs/DEBT_QUALIFICATION.md); historical results and their original input files remain unchanged. This additional admission requirement does not establish strict historical vintages, historical investability or predictive quality.
