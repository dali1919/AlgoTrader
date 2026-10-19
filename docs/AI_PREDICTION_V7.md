# AlgoTrader v7 — AI Prediction & Evidence

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## Implemented
- Deterministic, bounded agent from v6 (Brave/RSS, approved-source fetch, OpenAI evidence extraction, Budget Guard).
- New supervised event probability logistic model with L2, standardized features, chronological holdout, embargo, matured labels only, Brier/log-loss/calibration bins.
- Conditional abnormal return mean/standard deviation (simple event-conditioned historical estimate; **not** a trained causal impact model).
- Versioned immutable model artifacts in SQLite, SHA-256 training-data digest, forecast audit records.
- Evidence verifier checks exact quote, first-seen time, HTTPS, primary source and domain diversity; heuristic only.
- API to ingest labelled feature rows, train model, run predictions, inspect model.

## Critical limitations
- **No auto-labelling**: labelled rows are supplied by the operator, not inferred from news. Outcomes must be generated from point-in-time event definitions and market returns.
- **No calibrated event prediction is guaranteed**: model is flagged insufficient-evidence when Brier does not beat the constant prevalence baseline, or fewer than ten positive-impact samples.
- Validation is one chronological holdout; repeated rolling walk-forward, drift monitoring, independent validation, model registry approvals and multi-asset backtest integration remain.
- The event probability model predicts occurrence of a specifically defined event, not market direction. ScenarioExpectedAbnormalReturn is p × mean conditional return and assumes zero incremental impact in the alternative scenario; it is a simplified research statistic.
- No automatic promotion to strategies or broker. Live trading remains disabled.
- No new paid external API is used by training/inference. Existing research provider charges and rate limits still apply.
- `FirstSeenAt` from source collection is NOT necessarily the original market-publication time. FRED vintage and expectation histories remain missing.

## API (admin token required)
- POST /api/ai/training-rows (array of EventFeatureRow, max 5000)
- POST /api/ai/models/train { "category":"policy", "cutoff":"2026-10-01T00:00:00Z", "options":{"minimumSamples":30} }
- POST /api/ai/models/predict { "modelId":"...", "asOf":"2026-10-09T00:00:00Z", "features":[...] }
- GET /api/ai/models/{id}

Use X-Admin-Token set to ALGOTRADER_ADMIN_TOKEN. The schema is managed by idempotent CREATE TABLE statements for this additive v7 component; EF Core migrations for the broader v6 system still require migration planning.

## Validate
```
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln -c Release
dotnet run --project tests/Unit/AlgoTrader.Prediction.SmokeTests
```
Compilation was NOT executed in the packaging environment (no dotnet SDK). Treat as unverified until CI passes.
