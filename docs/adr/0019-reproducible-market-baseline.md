# ADR 0019 — Reproducible session-based market research baseline

Status: implemented for offline retrospective research.

## Context

Lots 1–5 qualify a fixed current-vintage market reconstruction, not predictive skill. Existing discovery and event-model paths already contain logistic training, while the Lot 5 fold primitive and qualified financial series are not automatically composed into those paths. A reproducible first experiment needs an explicit target, immutable inputs, train-only normalization and retained models.

## Decision

Keep the existing layers and .NET 8 dependencies. Domain records describe the frozen protocol, dated sessions, series identities and test windows. Prediction builds features/labels, calls ResearchWalkForward for purge/embargo, fits a shared LogisticModelFitter and evaluates two train-only prevalence references. Research.Runtime revalidates the externally hash-bound retained corpus, dated catalog, exact calendar and existing Twelve Data/Yahoo rule, then derives gross-reinvestment wealth using the existing financial convention.

An offline ResearchBaselineRunner writes a source receipt and protocol before fitting, exports each dataset and retains every model, normalization, probability and outcome. A separate Python implementation recomputes Decimal wealth, all features/labels, train-only normalization, probabilities and primary scores. Research reports carry ResearchControlsExecuted and PredictiveValidation=NotEstablished. The full solution's existing 80% global and changed-production coverage gates remain blocking.

The legacy EventProbabilityTrainer reuses the extracted logistic fitting core with its previous optimizer settings and training partition; it does not silently change to the new experiment. Existing HTTP paths are preserved. The baseline is invoked explicitly through its offline runner.

## Temporal and financial contract

- Exactly the retained ten-instrument basket, daily USD, 2016-01-01–2026-10-16; initial samples require 91 prices. No new vendor calls.
- HistoricalReconstruction only. End-of-day UTC decision timestamps are reconstructed eligibility conventions, not evidence of historical vendor publication or live execution.
- Target: any daily downside robust z-score <= -4 during the next five observed sessions, relative to a frozen 90-session median/MAD; scale floor 0.0001.
- Features: latest return, five-session return sum, trailing population volatility and drawdown. No macro or text features are silently substituted.
- Each dataset declares HorizonUnit=TradingSessions. HorizonDays retains its legacy wire name for the count; omitted unit retains calendar-day semantics and unchanged legacy JSON. The generic dataset integrity lower-bound check is preserved; the new builder independently verifies the exact observed-session horizon. This first baseline is scoped to the daily US reference basket.
- Test folds are half-open quarterly windows from January 2020. Training grows from the initial dataset, excludes the five preceding sessions and purges labels whose outcome or availability touches the test start. Final incomplete labels remain absent.
- Shared fitting standardizes only training data. The two baselines use training prevalence globally and per asset; fewer than 50 rows falls back to global prevalence.
- Brier, log-loss, average precision with ties, calibration and asset/year scores are retained. Circular moving-block bootstrap groups all assets of a session, with fixed seed 1731, 200 replicates and 20/60-session blocks. Small synthetic test folds omit unavailable intervals.

## Consequences

No new SQL schema, provider dependency, API or paid service is required. Existing dataset/run stores can preserve the outputs; a real isolated SQLite restart test verifies dataset and report persistence. Exported artifacts use a new directory per experiment to preserve earlier runs.

The existing probability model remains experimental. Negative results must remain visible. Quarterly retrospective retraining does not turn known historical crises into an untouched holdout. Macro and documentary ablations, a prospective prediction registry, additional statistical promotion criteria and pre-2008 stress qualification remain later increments.

Malformed/missing input, altered corpus or reference bytes, calendar discrepancies, duplicate assets, overlapping folds and zero useful folds fail. Insufficient individual folds are recorded as exclusions. A successful process means an executed research experiment, not a trading certification.
