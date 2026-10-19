# AlgoTrader v10: discovery-driven learning (Phase A / Phase B)

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## Scientific contract

**No named crisis, war, pandemic, or rate decision is hard-coded.** Market shocks are found from adjusted prices by the existing robust rolling detector. The researcher retrieves and timestamps archived news separately. The new module mines a deterministic, document-frequency-limited vocabulary from dated texts, investigates preceding documents, and tests whether document features improve *future* shock probabilities. Association is not proof of causality.

### Phase A — retrospective investigation

1. Scan <=500 instruments for price shocks, using only earlier returns to estimate the normal regime.
2. For each shock, list document IDs and textual features that were published and first observed in the preceding `PrecursorDays` window.
3. Export cases for human/AI inspection. The `Verified` flag is preserved; rumors remain unverified evidence, never ground truth.
4. Treat discovered cases as hypotheses. **Never report Phase A performance as out-of-sample prediction.**

### Phase B — historical simulation

1. Advance training cutoffs chronologically, using fixed fold steps.
2. Fit the vocabulary on documents first seen no later than each training cutoff.
3. Generate shock labels only when the forward horizon and embargo have matured before training cutoff.
4. Train regularized logistic classifier and baseline prevalence using training rows only.
5. Score subsequent unseen dates, never loading later documents or models trained in the future.
6. Compare Brier and log-loss to prevalence; compare return-error to a simple baseline. Export every timestamp, probability, model cutoff, realized outcome and evidence ID.

## Data requirements

`market.json` is an array of `{ "symbol":"ABC", "at":"2020-01-01T00:00:00Z", "adjustedClose":100.0 }`. All price series must be *point-in-time* adjusted; survivorship-free instrument universes and corporate actions must be independently validated.

`documents.json` is an array of `{ "id":"doc-1", "url":"https://...", "publishedAt":"2020-01-01T08:00:00Z", "firstSeenAt":"2020-01-01T09:00:00Z", "text":"...", "publisher":"...", "verified":false }`. `firstSeenAt` MUST be the historical availability timestamp, not the date an archive was downloaded today. **If it cannot be established, the source is not eligible for rigorous historical validation.**

## Commands

```
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln -c Release
dotnet test tests/Unit/AlgoTrader.DiscoveryLearning.SmokeTests
dotnet run --project tools/AlgoTrader.DiscoveryRunner -- market.json documents.json report.json
```

## Critical limitations and next production steps

- This implementation does not automatically crawl a historical news archive or reconstruct historically available versions of articles. Integrate licensed point-in-time archives and preserve snapshots and provenance before using real data.
- Token-frequency features are a reproducible baseline, **not** a trained semantic LLM, causal inference, independent-source verification, or reliable rumor classifier.
- The shock detector uses a rolling robust z-score; market-wide clustering, regime shifts and cross-asset propagation are not yet modeled.
- The return-impact baseline is unconditional mean forward return among shocks; it is not a validated conditional scenario model. No transaction-cost portfolio backtest is part of Phase B.
- Labels use daily observations and calendar-day horizons, so non-trading days, missing data and instrument calendars need production-quality alignment.
- Overlapping outcomes and correlated assets inflate apparent sample size. Use block bootstrap / clustered standard errors, purge event groups across folds and independent external datasets before making significance claims.
- Documents are not tied to specific symbols; features represent a common information environment. Asset-level topic mapping and deduplication are needed.
- No measured real-world model skill is claimed. Synthetic smoke tests are source code and were not run here because the .NET SDK is unavailable.
- No autonomous self-modifying or self-deploying model. New data should trigger a versioned offline training job, champion/challenger validation and human approval before promotion.
