# Technical ML learning and validation plan

Status: **execution tooling implemented; consult the dated execution receipt for actual market results**. Prospective predictive superiority remains unestablished.

## Objective and scope

Estimate an ordered return-class distribution independently at5,63 and252 observed trading sessions, then compare the probabilities against predeclared frequency and logistic references. Start with absolute next-open-to-horizon-close net price returns. Benchmark-relative research is a separate target/experiment. No dividends, total-return alpha or execution P&L are inferred from the current split-adjusted OHLC convention.

The editable operational package is [research/technical-learning](../research/technical-learning/README.md). Defaults are proposals frozen before evaluation, not empirically optimized parameters.

## Evidence-grounded feasibility

The retained [price research scope](certification/PRICE_RESEARCH_STABILITY.json) documents a fixed ex-post basket from2016-01-01 to2026-10-16: AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH, SHY, TLT and GLD. Its approved research-price convention is `ReinvestGrossAtEventClose-v1`. The retained baseline reader returns close-based gross-reinvestment session points. Those do not directly satisfy the new engine's `SplitAdjustedOHLCNoDividends` contract.

Original retained market payloads contain native OHLC fields, but existence of fields is not split-only adjustment, endpoint or calendar qualification. The corpus-wide count54,260 is not a count of qualified ML rows. The [execution workflow](TECHNICAL_LEARNING_EXECUTION.md) now audits all four prices and the retained calendar before exporting compatible OHLC. The dated execution receipt and its exact artifacts supersede preparation-only entries in [the qualification matrix](../research/technical-learning/data-qualification.csv).

The first pilot narrows the earlier10–20-asset ambition to the existing equity-ETF candidates: train on SPY/QQQ/VGK; reserve EWJ/EWH for external-asset scoring. This is a small fixed ex-post research universe, not a point-in-time equity-market sample. Underlying geography and correlated exposures limit generalization. AAPL/XOM belong to a subsequent stock study; SHY/TLT/GLD are excluded from this equity pilot. Extension to10–20 assets requires qualified inputs and a new frozen scope.

## Work packages and exit criteria

| Step | Owner | Output | Exit criterion |
|---|---|---|---|
| P01 | Data engineer | Split-only OHLC export, exact input hash, original-capture and calendar evidence | Reviewed input-bound qualification receipt; no invented OHLC or volume |
| P02 | Quant BA | Frozen universe/targets and scoped economic claims | Explicit absolute-price-return definitions and external-asset exclusions |
| P03 | Quant QA | Preparation audit and per-fold class counts | Mature purged partitions, sufficient history/support and native feature validation |
| P04 | ML engineer | Frequency, logistic and LightGBM development results | Exact artifacts reopened; every result/failure retained |
| P05 | ML engineer | Predeclared bounded configuration search | At most20 unique configurations per horizon; no confirmation-driven selection |
| P06 | Quant QA | Independent multiclass scoring/uncertainty review | Correct proper scores and dependence-aware confidence intervals |
| P07 | Quant research | Frozen-model external-asset diagnostics | Held-out assets never enter fitting, normalization or calibration |
| P08 | Quant BA + ML engineer | Actual prospective registration and forecast ledger | Registration precedes every eligible confirmation prediction |
| P09 | Data engineer | Longer history where needed | Primary medium/long windows become demonstrably feasible |
| P10 | Quant QA | Independent per-horizon verdict | All predeclared scientific gates evaluated on mature confirmation outcomes |

The [backlog](../research/technical-learning/backlog.csv) distinguishes implemented tooling from actual execution and prospective evidence. Automatic multiclass promotion remains outside this research workflow.

## Chronological experiment design

Use shared date boundaries across all assets; never randomly split rows. Training labels must mature strictly before calibration, and calibration labels strictly before test. Only outcomes mature by the evaluation cutoff are scored. The existing engine applies those purges separately for each horizon.

| Study | Minimum actual purged training span per selected asset | Calibration window | Test window | Preparation status |
|---|---:|---:|---:|---|
| Short primary,5 sessions | 5 years | 1 year | 6 months | Six development folds; execution conditional on actual OHLC/class/history audit |
| Medium primary,63 sessions | 8 years | 2 years | 12 months | Expected blocked under the documented reference depth |
| Medium exploratory,63 sessions | 6 years | 1 year | 12 months | Two development folds prepared under an explicit reduced-history deviation |
| Long primary,252 sessions | 10 years | 3 years | At least24 months | Blocked; empty folds deliberately prevent execution |

A220-bar feature warm-up and horizon-specific purging reduce usable history. The primary windows are planning requirements, not universal statistical sufficiency thresholds. More correlated assets do not create more independent market years. Insufficient class counts block a campaign even if nominal history is long enough.

All already-inspected history is development. Do not relabel2024/2025 or a failed experiment's test set as untouched confirmation. Historical folds may guide development; reported development scores are not the final unbiased performance claim. An optional nested chronological selection procedure must have its own implementation/evidence before being claimed.

## Classes, configurations and references

Five default classes use four horizon-specific cut points. The package sets a proposed minimum25 observations per class in both fitting partitions; this is a configurable computational gate, not a scientific power calculation. Freeze class definitions before the evaluated run. A three-class alternative is a different registered target and counts against the research-trial budget.

[selection-policy.json](../research/technical-learning/selection-policy.json) declares exactly18 configurations per horizon: two feature layouts times one logistic and eight LightGBM configurations. The fixed seed, cost assumptions, class thresholds and calibration method are not searched. Log every failed configuration, not only winners.

The forecast algorithm is fixed in each request. A development winner can be proposed for subsequent confirmation only after its selection and complete configuration are recorded. The prospective confirmation set cannot choose thresholds, features, algorithm, calibration, seed or evaluation rule.

The primary reference is past per-asset class frequencies with pooled past frequencies for an unseen asset. Use a separately declared logistic comparator. Cross-asset holdouts evaluate transfer; they do not replace a future-time confirmation set.

## Scientific acceptance

[acceptance-policy.json](../research/technical-learning/acceptance-policy.json) defines the proposed primary quantity:
`BrierSkill = 1 - ModelBrier / ReferenceBrier`, with a positive reference score.

Require positive point improvement and a positive lower95% confidence bound on untouched confirmation. Retain log loss, per-class calibration/support, confusion matrices, time/asset slices and external-asset results. Lower Brier alone does not establish better calibration.

Resample paired date blocks while preserving all assets within a date. The proposed starting block lengths20/63/252 and their sensitivity analyses must be reviewed using development-only dependence diagnostics before registration. Long overlapping outcomes are especially dependent; also inspect nonoverlapping252-session decisions. The independent multiclass moving-date-block evaluator is implemented for retrospective diagnostics. It does not establish confirmation or reuse the binary promotion gate.

One preselected model/reference comparison per horizon is primary. A joint three-horizon claim requires a declared multiplicity adjustment, such as Holm at family alpha0.05. Other asset/regime/configuration comparisons remain exploratory.

## Prospective activation and model lifecycle

[prospective-policy.json](../research/technical-learning/prospective-policy.json) is not activated.2026-10-21 is only the earliest proposed decision date. If activation occurs later, the first eligible session must also be later; recording a design today does not register predictions issued later as if they existed today.

Archive actual recording time, decision time, model/target/input IDs and the full probability vector before outcomes. Append the label only after actual entry/exit evidence is available. A252-session confirmation cannot mature in a few weeks. Monthly operational reviews are distinct from scientific evaluation dates and optional retraining cadence.

Refits/recalibrations create new candidate IDs and their own validation evidence. The current multiclass engine issues research manifests; automatic multiclass current/candidate promotion is not implemented and the binary gate is not reused. No deployment or automatic trading is authorized by this plan.

## Deliverables and current boundary

Implemented in this preparation increment: offline input-bound audit/materialization helper and financial-boundary tests. Prepared: four engine-compatible request templates, scope/selection/acceptance/prospective policies, documented data matrix, class-support exports and empty experiment/result/prospective ledgers.

The subsequent [execution workflow](TECHNICAL_LEARNING_EXECUTION.md) implements bounded search, native observation/external-asset exports, independent moving-date-block diagnostics and a hash-chained prospective journal. It audits actual retained OHLC and attempts each recipe only when its preparation passes. Consult the dated workflow receipt for executed qualification, class/history blockers and any trained candidates. Prospective confirmation requires actual future forecasts and mature outcomes. Software tests and a green CI are implementation evidence; they are not predictive validation.

## Methodological references

- [Chronological cross-validation](https://scikit-learn.org/stable/modules/generated/sklearn.model_selection.TimeSeriesSplit.html).
- [Probability calibration, independent calibration data and proper-score limits](https://scikit-learn.org/stable/modules/calibration.html).
- [Bailey et al., The Probability of Backtest Overfitting](https://www.davidhbailey.com/dhbpapers/backtest-prob.pdf).

