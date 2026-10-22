# Technical learning: executed results, 21 October 2026

## Evidence identity

The first completed market experiment used source `18f4f370375eb3521f9f9a16d14eb5aa7a67d3d5` in [pilot run 39640711840](https://github.com/dali1919/AlgoTrader/actions/runs/39640711840). Its [retained artifact](https://github.com/dali1919/AlgoTrader/actions/runs/39640711840/artifacts/12365497997) is `technical-learning-pilot`, ZIP SHA256 `40098476500787b605e1180fab4a624e181f7dda40535cf53c1ec1cd954b5a10`. The ZIP was downloaded and its SHA256 independently verified. Local independent recomputation reproduced every development bootstrap statistic and checked native Brier/log loss in all six folds. This identifies the tested source, not subsequent documentation edits.

## Input qualification

All ten inventoried instruments passed the bounded retained native/Yahoo full-OHLC comparison: AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH, SHY, TLT and GLD. Each has 2,713 sessions from 2016-01-04 through 2026-10-16; 108,520 price fields were compared in total. No field mismatch exceeded the frozen tolerance. Exported split-only OHLC file SHA256: `53d4423c58479f957d125e4e4ac0fc23a17afa9b3855808db2d1592cbf4d7f26`.

Qualification is scoped to current-vintage historical reconstruction, the retained US calendar and the fixed ex-post basket. Original source and corpus trust anchors are preserved. Volume is explicitly unqualified. These results do not establish historical-as-known prices, a point-in-time investment universe, total returns, or predictive performance.

## Short horizon: five-class development experiment

Training/calibration used SPY, QQQ and VGK only. Six chronological development folds cover July 2023 through June 2026, with independently purged calibration in each fold. All 18 configurations completed; none failed. The selection metric was development log loss relative to the past-frequency reference. Five class boundaries stayed fixed at -3%, -1%, +1%, +3%; the assumed round-trip cost was 20 bps.

Selected configuration `3ea0c47541b9f338b24d`: LightGBM, All50 features, 80 iterations, 7 leaves, learning rate 0.03, minimum 10 examples per leaf, one thread, seed 1919. Its mean log-loss difference versus the frequency reference was -0.04800270. The best logistic comparator's corresponding difference was -0.03676439. These comparisons select on development and are not unbiased confirmation estimates.

| Cohort | Rows | Distinct decision dates | Model Brier | Frequency Brier | Relative Brier improvement | Model log loss | Frequency log loss |
|---|---:|---:|---:|---:|---:|---:|---:|
| SPY/QQQ/VGK development | 2,253 | 751 | 0.706110 | 0.724110 | 2.486% | 1.368049 | 1.416052 |
| EWJ/EWH external assets | 1,502 | 751 | 0.773340 | 0.782004 | 1.108% | 1.540102 | 1.554035 |

The external assets entered evaluation only after configuration selection. Classifier, calibration, normalization and reference frequencies used training instruments alone. Their pooled training-frequency reference was frozen. The external evaluation refitted the selected configuration on the same training/calibration scope; actual resulting model IDs are retained in the artifact.

| Cohort | 20-date-block 95% skill interval | 40-date-block 95% skill interval |
|---|---:|---:|
| Development | [1.088%, 4.010%] | [1.121%, 4.066%] |
| External assets | [-0.126%, 2.412%] | [-0.299%, 2.527%] |

These are relative improvements in a probability loss, **not prediction accuracy, trading return or percentage-point hit-rate gains**. Date blocks preserve correlated assets and overlapping outcomes. Development intervals are post-selection descriptive diagnostics; they do not remove selection bias. External intervals include zero, so transferable predictive improvement is not established. No future-time confirmation has been observed.

The last-fold serving candidate from this run has model ID `868D5C85CB3F51F399D791B3A5EFE5A7A7F327A06D02B0B1BC3165DDFD3D0DE7`, 6,120 training rows, 735 calibration rows, and calibration knowledge through 2025-12-31T21:00:00Z. This is a frozen fold candidate; no final fit on all current history or deployed model is implied.

## Medium and long blockers

| Recipe | Actual result |
|---|---|
| Medium primary, 63 sessions | Blocked: fewer than eight purged training years per instrument, plus absent strong-bearish calibration examples |
| Medium exploratory, 63 sessions | Blocked: insufficient five-class calibration support in both folds |
| Long, 252 sessions | Blocked: the long-history recipe has no reviewed folds; its required ten purged training years plus three calibration years and two testing years are not established |

Medium primary calibration counts were `[0,81,589,563,84]` against the declared minimum 25 per class. Exploratory counts were `[0,49,212,273,27]` and `[8,112,210,229,2]`. More grid search cannot manufacture those missing examples. A three-class alternative or a different calibration/history design requires a separate explicit target/protocol and trial record; it is not silently substituted for this five-class experiment.

## Current decision

Short-horizon learning is operational and produces a modest retrospective candidate. External transfer remains statistically inconclusive. Medium/long market models are not available under the frozen recipes, so a complete real-market short/medium/long bundle is not issued. Prospective registration/forecast/outcome tooling is implemented, but actual confirmation remains inactive pending the frozen scientific review and future inputs. `PredictiveValidation=NotEstablished`; `ScientificGatePassed=false`. No automatic trading or promotion occurred.

See [execution procedures and configurable policies](TECHNICAL_LEARNING_EXECUTION.md) for reproduction. Software CI evidence is reported separately in the PR; successful software checks do not change this scientific verdict.
