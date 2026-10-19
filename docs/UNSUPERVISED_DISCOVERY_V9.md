# v9: Discovery-first intelligence

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

This module deliberately contains **no hard-coded historical event labels or dates**. It starts with adjusted-price time series, calculates trailing median/MAD log-return shock scores, and identifies statistically unusual moves. For each decision day, it creates a future shock label and checks which **previously published and observed** evidence features were present in the trailing window. It reports exposed and unexposed shock rates with smoothed relative risk.

## Critical limits

- Anomalies are not necessarily geopolitical; the model does not establish causation.
- News ingestion must preserve first-observed timestamps and historical publication timestamps. A modern search result containing old text does **not** prove historical availability.
- Rumors must be represented with provenance, uncertainty and contradiction tracking, never treated as verified facts.
- This implementation **does not automatically search and semantically interpret historical news**, estimate calibrated event probabilities, learn latent representations, or train a model from live data. It is a generic, auditable discovery primitive.
- Current associations use overlapping daily windows and are exploratory; significance and confidence intervals require purged grouped walk-forward testing and multiple-testing controls.
- Financial consequences require separate forward-return labels and scenario models with realistic execution costs.
- Restrict all studies to <= 500 assets; start with 10-20 liquid assets. No real trading.

## Run

`dotnet test tests/Unit/AlgoTrader.Discovery.SmokeTests`

The test is synthetic and should be executed in an environment with the .NET 8 SDK. No external data was downloaded or model fitted on real history in this release.
