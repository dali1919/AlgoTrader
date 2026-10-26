# Frozen medium-horizon corporate external validation

This increment is stacked on the fundamental/learned-fusion implementation PR #43. It makes SEC issuer identities configurable and expands the validation universe without changing the model recipe. Merge the implementation before this increment and retarget this PR to master afterward.

## Registered experiment

The frozen universe is `research/corporate-medium-validation/universe.json`. Development remains **AAPL and XOM**. Twelve other issuers are external: MSFT, CVX, JNJ, ABBV, PG, KO, CAT, UNP, HD, LOW, NEE and DUK. Their outcomes never enter fundamental fitting, candidate selection, technical fitting, meta fitting or calibration. Seven broad sectors are registered: technology, energy, healthcare, consumer staples, industrials, consumer discretionary and utilities. SEC submissions verify the declared CIK and ticker; captured SIC descriptions are retained. Sector groupings are research labels, not a licensed historical GICS classification.

The horizon remains 63 sessions, with the identical three-class boundaries, next-open labels, 20 bp round-trip cost assumption, six fundamental features, L2/history candidate grid, chronological partitions, class support, seed, calibration and learned-fusion options. AAPL/XOM price objects and original SEC captures are reused exactly. No external result selects a parameter or excludes a losing issuer.

The run is retrospective. New corporate raw payloads are captured today and used only in explicit HistoricalReconstruction mode with the existing conservative filed-date availability policy. Current large-cap selection introduces survivorship and convenience-sample bias. Financials and real estate require a separate feature semantics review; materials and communication services are not represented. Market data use captured Yahoo chart split-adjusted OHLC without dividends; volume remains unqualified and masked. Basic OHLC/calendar/order/identity checks do not constitute independent-provider numerical certification.

## Configuration changes

`FundamentalStudyRequest.CorporateCiks` accepts a symbol-to-ten-digit-CIK dictionary. Omitting it preserves the original AAPL/XOM mapping. Providing it requires every selected corporate symbol to resolve explicitly. Duplicate CIKs across ticker aliases are rejected to preserve issuer independence. The research loader and feature snapshots use the same registry. Undeclared source issuers do not enter fitting or feature construction.

No classifier, feature formula, decision threshold or selection metric changes. The collector fails on SEC identity mismatch, missing/invalid prices, duplicate or unordered sessions, capture hash mismatch or incomplete declared history. It retains raw captures and actual capture timestamps. Existing capture bytes are never silently refreshed.

## Reproduction

Run from the repository root. Obtain the retained initial control price series and SEC source corpus from the initial research evidence archive. Keep all paths absolute in executed requests.

```sh
python scripts/collect-corporate-validation.py research/corporate-medium-validation/universe.json /absolute/initial/series.json /absolute/initial/sources /absolute/expanded/data
```

Copy `research/corporate-medium-validation/request.template.json` and set `PriceSeriesPath` and `SourceDirectory` to those collected paths. Keep all other fields unchanged. Use a fresh output directory:

```sh
dotnet run --project tools/AlgoTrader.Fundamental.ML.Runner -- study /absolute/request.json /absolute/expanded/study
python scripts/analyze-learned-fusion.py /absolute/expanded/study/learned-fusion
```

For the regression campaign, reuse the original full corporate request with `LearnedFusion` set to the same frozen options. The independent comparison checks every original class, mode and probability, plus the expanded campaign's development control:

```sh
python scripts/analyze-corporate-external.py research/corporate-medium-validation/universe.json /absolute/expanded/study /absolute/regression/study /absolute/original/learned-fusion /absolute/comparison.json
```

Missing fundamental coverage is explicitly reported. Paired predictive scores apply only to covered rows; separate technical fallback archives must not be presented as successful fundamental validation. A blocked first fold is retained rather than weakening minimum support. No portfolio return or universal model promotion follows from probability-score gains.

## Local verification

The new issuer-registry tests first failed to compile because the registry did not exist, then passed after implementation. The price-qualification tests first failed with a missing collector and then exposed an unordered-date representation bug, which was corrected before collection. Final local checks: 47 fundamental/ensemble NUnit cases, 62 unchanged Technical NUnit cases and seven collector/audit Python cases pass. Twelve separate assemblies compile with warnings as errors. SDK/MSBuild startup remains unavailable locally; full repository CI and both 80% coverage gates are required.

Executed results and coverage limitations are recorded below and in the retained research archive.

## Coverage diagnosis

The last Revenue observation recognized by the frozen standard-tag mapping is 2013-09-30 for NEE and 2018-03-31 for DUK. Their 2024–2026 snapshots therefore fail the 180-day freshness requirement. This run retains their Technical-only fallbacks and does not extend revenue aliases after seeing test coverage. All ten other external issuers have 625 paired medium-horizon test rows across the five supported folds. Utilities are registered but not predictively validated.

The independent audit reconstructs every paired class from the retained next-session open, horizon close and declared cost before scoring. It also scores the registered external universe with Technical-only coverage fallbacks included, keeping covered-only predictive comparisons separate from operational service.

## Executed results, 26 October 2026

Positive gain means lower loss versus the identical Technical control. No external issuer outcome was used to select this recipe.

| Scope | Rows | Log-loss gain | Brier gain |
|---|---:|---:|---:|
| Covered external issuers (10) | 6,250 | +1.228% | +1.246% |
| All registered external issuers, including coverage fallbacks (12) | 7,500 | +1.018% | +1.033% |

| External sector | Paired rows | Log-loss gain | Brier gain |
|---|---:|---:|---:|
| ConsumerDiscretionary | 1,250 | +0.564% | +1.007% |
| ConsumerStaples | 1,250 | +8.140% | +8.641% |
| Energy | 625 | +0.779% | +0.706% |
| HealthCare | 1,250 | -3.796% | -4.275% |
| Industrials | 1,250 | +3.218% | +3.254% |
| Technology | 625 | -6.598% | -7.796% |
| Utilities | 0 | Not covered | Not covered |

The external aggregate improves modestly over Technical, but the arithmetic grid achieves lower external loss than learned fusion (log loss 1.091541 vs 1.093017; Brier 0.661255 vs 0.662806). Sector results are heterogeneous: healthcare and the external technology issuer degrade. This does not establish universal superiority of learned fusion. Utilities are not fundamentally validated. Dependence-aware medium-horizon intervals remain unsupported under the retained minimum independent-block rule.

The full original corporate campaign was rerun: all 2,752 short/medium observations reproduce exactly, with maximum probability error zero. The 1,250 development medium observations in the expanded run also reproduce exactly. Native persisted fusion replay covers all 7,500 paired development/external observations with maximum error zero. The independent audit reproduces every paired class and score.

The initial implementation PR remains draft: CI confirms solution builds and test execution, but its measured changed-source coverage was 53.2% against the unchanged 80% requirement (global coverage 89.9%). A passing native end-to-end campaign test has been added to that implementation PR; its revised CI coverage is pending; no approval to merge is implied by the scientific results.
