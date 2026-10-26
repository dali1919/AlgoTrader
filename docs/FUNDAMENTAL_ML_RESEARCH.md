# Fundamental ML research and technical integration

This increment adds an offline, point-in-time fundamental classifier and a chronological probability ensemble. It does not grant predictive certification, production API availability or trading authority.

The [learned-fusion extension](LEARNED_FUSION.md) adds continuous native meta-model coefficients trained on independently verified OOF base probabilities. The arithmetic grid below remains its matched comparator; the new mode has separate results and support fallbacks.

## Implemented components

| Project | Responsibility |
|---|---|
| Fundamental.Features | Version-aware facts, strict/reconstructed knowledge modes, cumulative-flow normalization, corporate/macro features, immutable content identities and indexed as-of reads |
| Fundamental.Sources | Bounded official SEC/ALFRED payload parsing, declared SEC tag priority, conservative source-date availability, optional explicitly mapped debt components |
| Fundamental.ML | Native ML.NET regularized multiclass logistic fitting, training-only preprocessing, missingness/age inputs, independent temperature calibration, serialization, inference ports and an injected shared model-store adapter |
| Ensemble.ML | Compatible ordered distributions, chronological weight selection, content-bound weight inference and explicit technical-only fallback |
| Fundamental.Research | Bounded inner search, purged calibration/weight/test phases, paired study, source/model archives, operational coverage and native replay |
| Fundamental.ML.Runner | Explicit local study and replay commands, optional existing SQLite ML store |

The original technical target builder and predictor are reused. No manually weighted technical score is used as an ML input. Fundamental and technical share the exact target identity, class ordering, next-open entry, exit and cost convention. Corporate accounts and global US macro context are separate study profiles.

Sources remain owned by Equity/Macro. This research adapter consumes retained official response bytes; it does not replace the existing ingestion services. The optional model repository reuses `IMlResearchStore` and the existing SQLite adapter. Candidates are retained without promotion. Feature snapshots and source lineage are archived as immutable campaign JSON; full shared-feature-store ingestion remains a follow-up.

## Temporal rules

`AvailableFrom` is a conservative usable bound, distinct from the actual `FirstObservedAt`. Historical reconstruction can use an earlier documented source version; strict mode also requires that version to have been captured before the decision. Today's download cannot populate a historical strict campaign.

When only a source date is available, use the following midnight in its native timezone: New York for SEC filings and Chicago for ALFRED vintage snapshots. This intentionally delays availability; it is not a claim about the exact intraday release time. Decisions at the availability boundary are excluded. Derived quarters inherit the latest availability/observation of their components. Future revisions and amendments never modify earlier snapshots.

The collection script retains monthly ALFRED snapshots with date-stamped headers, source URLs, actual capture times and SHA-256 hashes. It never substitutes current FRED observations for a failed vintage. Monthly sampling can lag real releases and cause stale/missing features; it is disclosed in the plan. SEC aliases use declared priority, not sums. Custom taxonomies, broad IFRS coverage and unresolved issuer reorganizations remain outside this profile.

## Execute

```sh
python scripts/collect-fundamental-research.py /absolute/new-source-corpus
dotnet build tools/AlgoTrader.Fundamental.ML.Runner/AlgoTrader.Fundamental.ML.Runner.csproj
dotnet test tests/Unit/AlgoTrader.Fundamental.ML.Tests/AlgoTrader.Fundamental.ML.Tests.csproj
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- study request.json /absolute/new-study /absolute/ml.db
python scripts/analyze-fundamental-study.py /absolute/new-study
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- replay /absolute/new-study /absolute/retained-series.json
```

The database argument is optional. Select a new output directory every time. Model payloads are saved/reopened before scoring; database-backed runs also stage/read the exact fundamental candidate through the injected shared port. `replay` requires the exact qualified price-file checksum and rechecks snapshots, labels, targets and raw/calibrated/combined native probabilities.

The request binds dataset identity, retained price/source locations, profile, development/external symbols, horizons and explicit temporal folds. Each fold has calibration start, weight-selection start, test start/end. Inner validation precedes calibration; training labels crossing its start are purged. Default fundamental search is L2 `{0.01,0.1,1}` × history `{5 years,all}`. Its inner ranking uses raw probabilities, never the temperature fitted on those inner labels. Final calibration is separate. Ensemble weights `{0,.25,.5,.75,1}` use mature out-of-training development forecasts before the outer test.

The technical control retains all available covered development training rows regardless of the fundamental history winner. References come from that declared historical control. Report the matched experiment rather than directly comparing its scores with older campaigns that used different training/calibration boundaries.

Study settings include `MinimumFeatureCoverage`, per-feature training coverage, freshness, minimum class/calibration/weight support and fixed grids. Coverage is checked before fitting. Unsupported recipes produce an explicit status; missing classes are not fabricated. Relative targets require a benchmark extension and are rejected by the current study driver. The underlying shared target contracts remain unchanged.

The current corporate research adapter explicitly maps AAPL/XOM CIKs. Extending the candidate basket requires declared issuer mappings, tag review and qualified prices before selecting a new campaign. The monthly macro profile contains FEDFUNDS, CPIAUCSL and UNRATE; it describes global US conditions on non-US ETFs, not their local corporate fundamentals.

## Executed local evidence, 26 October 2026

Official source collection completed 428/428 captures: 426 monthly-vintage responses and two companyfacts files. Prices reuse the retained ten-instrument qualification file, selecting the five ETFs or AAPL/XOM according to the campaign.

Corporate inputs use revenue growth, net margin, operating-cash-flow/assets, accruals, net-income growth and asset growth. Operating margin is unavailable in the default XOM mapping; no pretax-income proxy was silently substituted. Debt tags are incomplete across XOM history. Those features remain implemented but excluded from this data-qualified profile. The first partially observed corporate recipe blocked most folds on 80% per-feature training coverage. A separately frozen complete-case diagnostic made the usable windows explicit. Both are retained; this is retrospective research, not a fresh holdout.

| Profile/horizon/cohort | Paired rows | Relative log-loss gain vs served technical | Relative Brier gain |
|---|---:|---:|---:|
| Corporate / medium / AAPL + XOM | 1,250 | +5.157% | +5.141% |
| Corporate / short / AAPL + XOM | 1,502 | +0.054% | +0.052% |
| Macro / medium / development ETFs | 1,719 | −1.446% | −1.076% |
| Macro / medium / external ETFs | 1,146 | −2.174% | −1.862% |
| Macro / short / development ETFs | 2,097 | −0.791% | −0.414% |
| Macro / short / external ETFs | 1,398 | +0.927% | +0.686% |

Positive means better; the Brier is the sum of class-squared errors. Scores average assets within each decision date. Independent Python recomputation matches native study summaries. The optimized source-state index reproduced every original snapshot ID in both profiles.

Corporate medium improves in aggregate on both AAPL (4.61% log loss) and XOM (5.69%). It improves in four of five eligible half-year folds but deteriorates in 2026H1 (−4.21% log-loss gain). Four folds choose technical weight zero, so the main finding is fundamental-only information outperforming this technical control, not demonstrated complementarity between two engines. Corporate external-issuer validation has not been run.

Declared block rules require at least four horizon-sized blocks per fold and eight overall. Medium folds do not meet them; uncertainty intervals are explicitly unavailable. Corporate short intervals include zero. External ETF short improvements coexist with development deterioration and reused historical testing. Long-horizon weight-selection/class support remains blocked. Consequently the requested general superiority gate is **not established**, and no PR/promotion is justified as validated on this evidence.

## Verification boundaries and remaining work

Twelve distinct assemblies compiled through the .NET 8.0.415 Roslyn compiler with warnings treated as errors and project-reference closure respected. Native NUnitLite ran the actual separate production/test assemblies: 27 new fundamental/ensemble tests and 62 technical regression tests passed, including real isolated SQLite staging/reopen and native logistic/LightGBM tests. Red/green logs, XML and exact auxiliary commands are retained in the delivery evidence.

The environment's `System.Diagnostics.Process` lookup fails during MSBuild startup. Standard solution build/test was attempted but could not run. The local fallback is not a substitute for full repository CI or its unchanged 80% global/changed-source coverage gates. This checkout materializes the ML dependency subset at remote source revision `3489fa0b45f4fd22d6a377158afc7c7ec4754c62`; it is not a fully cloned repository. The delivery overlay must be applied to that real repository revision before ordinary solution/CI validation.

Remaining specification work: production Research.Api endpoints and hosted lifecycle/DI composition, full shared feature-store readback, broader corporate mappings/universe, optional valuation/local-macro features, independent prospective confirmation, and the separate portfolio simulation with turnover/costs/drawdown. Classification gains do not establish profitability. These gaps must not be described as completed production integration.
