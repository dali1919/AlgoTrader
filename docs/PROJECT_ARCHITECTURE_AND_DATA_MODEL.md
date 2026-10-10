# AlgoTrader Architecture and Data Model

> Reference snapshot for PR #7 (`codex/free-historical-data-providers-2026-10-10`). This document describes the implementation on that branch; configuration and schemas may evolve.

## 1. System overview

AlgoTrader is a modular quantitative research application. The solution separates HTTP hosting, research workflows, market-data ingestion, analytics, trading research, and persistence. The boundaries are pragmatic rather than strict: for example, market-history synchronization currently coordinates concrete persistence stores.

| Project | Responsibility |
| --- | --- |
| `AlgoTrader.Host` | Main ASP.NET Core MVC API, dependency-injection composition root, protected application endpoints, health probes, and background-service startup. |
| `AlgoTrader.Benchmark.Api` | Local Swagger API for calling provider implementations directly; requests may consume provider quota. |
| `AlgoTrader.Domain` | Core research concepts, source documents, and observations. |
| `AlgoTrader.Application` | Research orchestration, pipelines, filtering, and quota/cache abstractions. |
| `AlgoTrader.MarketData` | Provider clients, symbol mapping, response parsing, and historical-market synchronization. |
| `AlgoTrader.Infrastructure` | SQLite persistence, EF Core/ADO.NET access, repositories, and transactional metadata/outbox storage. |
| `AlgoTrader.Quant` | Statistical models and quantitative calculations. |
| `AlgoTrader.Trading` | Strategy configuration, backtests, portfolio positions, and order-intent groundwork. |
| `AlgoTrader.HistoricalIntelligence` | Historical events, event contexts, analog matching, and impact analysis. |
| `AlgoTrader.Prediction` | Event feature rows, model records, and forecasts. |

`AlgoTrader.Host` uses feature-focused MVC controllers and constructor injection. Startup is split into named service-registration, initialization, and HTTP-pipeline responsibilities. The standalone Benchmark API has provider-focused controllers.

## 2. Main data flows

### Market history

1. The configured asset universe maps stable internal symbols to provider tickers.
2. The synchronizer checks locally stored coverage and requests missing or stale daily bars.
3. Twelve Data is the primary source for daily history; Alpaca Basic (IEX) fills remaining gaps. Alpha Vantage is available in Benchmark Test for weekly OHLCV checks through its `TIME_SERIES_WEEKLY` endpoint.
4. Requests are batched and paginated according to provider constraints. Synchronization uses a short overlap and idempotent upserts to repair recent boundaries without reloading complete history.
5. OHLCV is written to the industrial database; closing prices are also written to the research database for historical analysis.

The initial daily import starts at 2015-01-01 by default and is configurable. The protected `POST /api/data/market/bootstrap` route supports repeatable bootstrap. The default universe is eight US-listed ETF proxies, configurable under `DataHub:Assets`: `SPX`→`SPY`, `NDX`→`QQQ`, `STOXX600`→`VGK`, `NIKKEI225`→`EWJ`, `HSI`→`EWH`, `UST_SHORT`→`SHY`, `UST_LONG`→`TLT`, and `GOLD`→`GLD`. These are ETF proxies, not cash indices, spot gold, or direct sovereign-bond prices.

### Research and source archives

Research workflows collect and filter documents/observations, record source material, and may produce signals. External news candidates are discovery inputs; they are not automatically treated as verified historical events. Macro observations and vintages retain dates and source provenance where available.

### Historical intelligence and prediction

Historical events can be linked to contexts and market history for analog and impact analysis. Prediction training rows record features and outcome timing; models and forecasts are stored separately. The temporal fields are intended to support point-in-time reasoning, but provider price revisions and incomplete historical vintages mean the stores are not a complete point-in-time market-data archive.

### Trading research

Strategies, runs, and positions support research and backtesting. `Orders` and `Outbox` provide order-intent and transactional-outbox groundwork; this implementation does not execute broker orders or constitute a live-trading system.

## 3. Storage map

The application creates two local SQLite databases. Paths are relative to the process working directory unless configured otherwise. The `data/` directory and `*.db` files are ignored by Git.

| Database | Default path | Main contents |
| --- | --- | --- |
| Research database | `data/algointelligence.db` (`Research.DatabasePath`) | Documents, signals, quota reservations, historical events and contexts, close-only historical bars, strategy configurations, and position states. |
| Industrial database | `data/algtrader-industrial.db` | Full OHLCV market bars, instruments, strategy runs, order intents/outbox, news candidates, macro observations/vintages, document snapshots, and prediction training/model/forecast records. |

### Research database tables

| Table | Purpose and key fields |
| --- | --- |
| `documents` | Collected research material: mission, title, URL, content, seen status, and hash. |
| `signals` | Model output JSON associated with a document through `document_id`. |
| `reservations` | Usage accounting by category, amount, actual usage, day/month, and status. |
| `historical_events` | Event category/region, `occurred_at`, `first_known_at`, severity/surprise, source URL, and description. |
| `historical_bars` | Close-price series keyed by `(symbol, ts)`. |
| `historical_contexts` | Context features keyed by `event_id`, with a relationship to `historical_events`. |
| `strategy_configurations` | Strategy settings JSON and update timestamp. |
| `position_states` | Current research position state keyed by `(portfolio, symbol)`. |

### Industrial database tables

| Table | Purpose and key fields |
| --- | --- |
| `MarketBars` | Full OHLCV series, composite key `(Symbol, TimestampUtc)`; written through the ADO.NET persistence path. |
| `Instruments` | Instrument metadata keyed by `Symbol`. |
| `StrategyRuns` | Strategy run history, indexed by `(StrategyId, StartedUtc)`. |
| `Orders` | Order intents with unique `ClientOrderId`. |
| `Outbox` | Transactional work queue, indexed by `(ProcessedUtc, CreatedUtc)`. |
| `external_news_candidates` | Unverified news/event candidates discovered from external sources such as GDELT. |
| `external_macro_observations`, `macro_vintages` | Macro series values and dated/source-aware versions. |
| `document_snapshots` | Source URL/text/publisher and published, available, and collected timestamps; also availability basis, content hash, symbols/claims JSON, and kind. |
| `ai_training_rows` | Event-linked feature rows and outcomes, including `as_of`, `outcome_known_at`, `occurred`, `forward_return`, and evidence URL. |
| `ai_models` | Trained model records by category, training time, cutoff, and serialized model. |
| `ai_forecasts` | Forecast output linked to a model and forecast timestamp. |

## 4. Identity, relationships, and time

- **Internal symbol vs provider ticker:** internal IDs remain stable for the application; `ProviderSymbols` map them to each provider's market symbol.
- **Event vs discovery candidate:** an external candidate is evidence for investigation, not a verified event record.
- **Event time vs knowledge time:** `occurred_at` represents when an event happened; `first_known_at` represents when it was first known to the system. Document snapshots also distinguish publication, availability, and collection times.
- **Market-bar identity:** bars are identified by symbol and UTC timestamp. The same source bars are stored in two shapes: OHLCV in `MarketBars` and close-only values in `historical_bars`.
- **Relationship enforcement:** some relations, such as historical context to event, are explicit foreign keys; other links use logical identifiers and are not all enforced by SQLite foreign keys.

## 5. Runtime boundaries and caveats

- Host routes under `/api/*` require `X-Admin-Token`. `/health`, `/health/live`, and `/health/ready` are public.
- DataHub and Research background workers are disabled by default in configuration; manual API synchronization routes are available. `/api/data/sync` also covers macro/news synchronization.
- The provider benchmark endpoints call live APIs and can consume quota. Keep API credentials in environment variables; tracked settings use empty placeholders.
- The synchronizer optimizes provider usage by checking coverage, batching requests, skipping complete/fresh assets, and overlapping recent data. It does not guarantee detection of every internal gap in a series.
- Historical provider prices can be revised after the fact. Stored adjusted bars and source vintages do not, by themselves, provide a complete point-in-time reconstruction.
- The application is a quantitative research prototype. Backtests and forecasts are not evidence of validated or profitable live trading.

## 6. Code and implementation references

- [Host MVC structure](HOST_MVC_STRUCTURE.md)
- [Market-data providers](MARKET_DATA_PROVIDERS.md)
- [Data providers](DATA_PROVIDERS.md)
- [Prediction data model](DATA_PREDICTION_V6.md)
- [`MarketHistorySynchronizer`](../src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs)
- [`TradingDbContext`](../src/AlgoTrader.Infrastructure/TradingDbContext.cs)
- [`HistoricalSqliteStore`](../src/AlgoTrader.HistoricalIntelligence/HistoricalSqliteStore.cs)
- [`PredictionSqliteStore`](../src/AlgoTrader.Host/PredictionSqliteStore.cs)
- [`HostServiceRegistration`](../src/AlgoTrader.Host/HostServiceRegistration.cs)
- [`HostApplicationPipeline`](../src/AlgoTrader.Host/HostApplicationPipeline.cs)

