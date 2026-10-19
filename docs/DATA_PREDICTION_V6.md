# AlgoTrader v6 — Data Hub & Historical Scenario Predictions

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## Scope (implemented)

- **Alpha Vantage**: opt-in daily OHLCV connector using TIME_SERIES_DAILY compact JSON, parsed and validated, inserted into the existing **ADO.NET** MarketBars repository and HistoricalIntelligence bar store. Historical bars use a conservative 23:00 UTC session timestamp. These bars are **not corporate-action-certified total-return data**.
- **FRED**: opt-in public CSV series ingestion to `external_macro_observations` with ingestion timestamp. **IMPORTANT:** these are the latest *revised* values, NOT historical vintages. Do not use them in a historical point-in-time backtest until an ALFRED vintage-aware adapter is added.
- **GDELT DOC API**: opt-in news *discovery* into `external_news_candidates` with source, URL, GDELT seen date and local first-seen timestamp. These records are NOT automatically promoted to verified historical events. GDELT indexing time is not necessarily original article publication time.
- **Scenario prediction**: `POST /api/predictions/event-impact` calculates the empirical distribution of benchmark-adjusted returns following **verified historical events** imported via the existing `/api/historical/events` endpoint. Enforces a minimum sample count, an as-of date, and completed outcome windows. This is a descriptive conditional analog estimator, **not** a trained event-probability classifier or calibrated forward trading signal.
- **Worker**: optional periodic synchronization with bounded retry for safe GETs, per-source error isolation and structured logs. Admin-only manual sync. Data sources can change format/terms or rate limits.

## Start

1. Open `AlgoTrader.sln` in Visual Studio 2022 with .NET 8 SDK.
2. `dotnet restore AlgoTrader.sln && dotnet build AlgoTrader.sln -c Release`
3. Set a strong `ALGOTRADER_ADMIN_TOKEN` in environment variables.
4. In `src/AlgoTrader.Host/appsettings.json`, configure `DataHub:Assets` (including each asset's `AssetClass` and `ProviderSymbols` mapping), `DataHub:MarketDataProvider`, `DataHub:MacroDataProvider`, `DataHub:FredSeries`, `DataHub:NewsQueries`. `DataHub:Enabled` defaults to **false**.
5. `dotnet run --project src/AlgoTrader.Host`
6. All `/api/*` routes require `X-Admin-Token` matching `ALGOTRADER_ADMIN_TOKEN`. Trigger `POST http://localhost:5080/api/data/sync` with that header. This performs external HTTP requests; Alpha Vantage requires `ALPHAVANTAGE_API_KEY`; its free tier returns only 100 recent daily bars and exact index data/full history are Premium. FRED/ALFRED requires a free API key in `FRED_API_KEY`.
7. Read `GET /api/data/news?limit=20` and `GET /api/market/bars/SPY.US?from=2020-01-01T00:00:00Z&to=2026-01-01T00:00:00Z` with the same header. `/health/live` and `/health/ready` remain available without authentication.
8. Populate historical event records with independently verified occurrence and **first-known** timestamps, and sufficiently long benchmark bars. Then request:

```json
POST /api/predictions/event-impact
{
  "symbol": "SPY.US",
  "benchmarkSymbol": "QQQ.US",
  "eventCategory": "monetary_policy",
  "horizonBars": 5,
  "minimumSamples": 5,
  "asOf": "2026-01-01T00:00:00Z"
}
```

If fewer than five completed, aligned, verified event outcomes exist, returns HTTP 422 instead of inventing predictions. For a market-neutral benchmark, SPY and QQQ are only an illustration, not a recommended pair.

## Data lineage and important limitations

- Existing ResearchAgent / OpenAI extraction remains separate and opt-in. News discovery alone does **not** prove the truth of an event; promote only verified events after source checks.
- The **probability that an event will occur** is not implemented or claimed. Requires point-in-time labeled datasets, calibrated training, walk-forward validation and leakage testing.
- FRED latest values can be revised. Use ALFRED historical vintages for backtests, and independently validate release calendars and timestamps.
- Daily Alpha Vantage data does not capture intraday surprise windows, delisted constituents, or survivorship bias. Confirm redistribution rights before commercial use.
- Repeated articles, clustered shocks and macro confounders violate the assumption of independent observations; naive empirical intervals may be overconfident.
- API endpoints are not secured for public deployment. Bind to localhost, add auth, TLS, rate limits, audit logging and network controls before hosting externally.
- No broker connection is enabled. No automatic trading based on the prediction endpoint.
- This environment did not provide .NET SDK, so compilation and integration tests must be run on a .NET-equipped machine.

## Next production acceptance gates

1. Build all projects and run smoke tests in CI.
2. Record live integration fixtures for Alpha Vantage/FRED/GDELT; verify content-type and response size limits.
3. Historical ALFRED vintage backfill, release timestamps, trading calendars, adjusted prices and delisting coverage.
4. Separate data discovery, verified events, and market-impact training sets; add time-based purged cross-validation.
5. Calibrated event probability classifier with genuine out-of-sample Brier/log loss, and conditional impact distributions.
6. Provider contracts, licensed market data, SLOs, backups, observability, reconciliation and disaster recovery.
