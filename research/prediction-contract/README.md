# Prediction research contract

Status: design and validation requirements, not a change to serving behavior.

## Objective and horizon

The first decision problem is to rank the qualified US equity panel by its expected **63-session cash-distribution return relative to the equal-weight return of that exact panel**. This is distinct from predicting an absolute price rise. Freeze the target identity, entry/exit sessions, currency, cash entitlement, corporate-action policy and benchmark before training. The Python cash-return experiment does not silently retarget the existing .NET price-only classifiers.

Keep exact configurable session horizons. Existing 5/63/252 defaults and named per-target aggregation are reusable; broad labels such as one week to three months do not define a training target. Treat other horizons as experimental until each has its own evidence. A five-year forecast requires sufficient independent mature cohorts and is deferred.

## Experts and aggregation

Retain complete class-probability vectors, missing-expert indicators, context, target identities and feature timestamps in the existing aggregator. Do not replace these with ambiguous scalar quality scores. Proposed technical/fundamental/macro dominance by horizon is a hypothesis to test through matched-panel ablations, not a prescribed coefficient or a constraint guaranteeing performance. LightGBM learns conditional splits rather than a single set of linear weights.

Run Ridge technical-only, fundamental-only and combined with identical labels, admitted dates, issuers, maturity boundaries, date weights, regularization and refit cutoffs before further ensemble expansion. A successful incremental claim requires the combined model to beat both single-source models under the registered uncertainty and time-stability gates. Failure must remain visible; no ensemble activation is justified by software CI alone. Existing four cash/price inputs are the technical proxy for this experiment, not the deployed 50-feature technical expert. Macro incremental value is a separate later experiment. News and sentiment remain excluded.

## Output semantics

Separate (1) calibrated probability of a precisely defined absolute-return event, (2) an expected relative return or ranking, and (3) descriptive business-quality measures. A ranking percentile is not a probability of a price rise. ROIC or profitability does not alone imply undervaluation. StrongBullish must refer to an explicit return boundary, not simply greater certainty.

The current maximum class probability is class certainty, not independent validation reliability. Future output contracts should expose the target and horizon, forecast kind, as-of time, model/version, data quality and freshness, validation status and calibration evidence where applicable. Do not publish an invented second confidence percentage. Explanatory feature contributions are model explanations, not causal claims.

An administrator action, if implemented, must be a separate audited decision containing actor, timestamp, reason and original forecast reference. It must not rewrite the immutable forecast or realized outcome used for learning. Override details were not specified in the proposal.

## Three separate validation gates

1. Data and software: timestamp/source/formula checks, known cash entitlement, qualified corporate actions, target identity, strict label maturity, reproducible model replay and financial-boundary tests. Historical reconstruction is not proof of observed real-time ingestion. Current surviving twenty-name coverage is not a historically investable universe.
2. Predictive: fixed simple controls, matched panels, temporal separation, overlap-aware uncertainty and stability. Reused 2024–2026 outcomes remain exploratory. Genuine confirmation requires predictions recorded before new outcomes, or an independently reserved untouched dataset; an old issuer cohort reused for training is not a holdout.
3. Economic: a separate holdings/cash ledger with execution, costs, turnover, dividends and noncash actions, benchmark and risk exposures. Overlapping forward-return spreads are not a strategy return series and cannot establish CAGR, Sharpe or net alpha.

Only progress after the preceding gate is satisfied. A next prospective campaign must freeze its universe, target, trained candidate, refit schedule, baseline, sample/precision requirements and decision rule before observing outcomes. Do not choose the winner retrospectively from repeated tests of the same period.
