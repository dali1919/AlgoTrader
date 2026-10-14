# AlgoTrader — Modular financial research (.NET 8)

The current architecture is described in [Architecture and data model](docs/PROJECT_ARCHITECTURE_AND_DATA_MODEL.md), [Business APIs](docs/HOST_MVC_STRUCTURE.md) and [Operations](docs/OPERATIONS.md). The [14 October architecture audit](docs/ARCHITECTURE_AUDIT_2026-10-14.md) records confirmed gaps and acceptance criteria. It reviews the green PR #20 code; that PR was still open at audit time.

Four independently executable APIs own Data, Analysis, Research and Trading routes/workers. The compatibility Host exposes the existing combined surface. Specialist persistence contracts are provider-independent; SQLite adapters and platform stores have explicit project ownership. Full documentary text is stored inline or encoded in the database and read with integrity checks.

The reviewed code passed all five GitHub workflows, including Release/Debug builds, 563 discovered NUnit tests, additional architecture/acceptance checks and real startup/restart of the four APIs. Coverage: 89.1% global and 88.1% changed. These are engineering checks, not a financial-performance or deployment certification. Prioritize the audit's market write/read ownership and revision-aware discovery findings before relying on strict historical research. No live broker execution or completed Aggregation is provided.

## Historical v5 foundation

- EF Core trading metadata, order intent/outbox atomic transaction, dedicated industrial SQLite DB.
- ADO.NET prepared/batched OHLCV upsert and historical queries.
- Bounded retry helper for idempotent HTTP GET, structured JSON logs, HTTP error trace IDs, liveness/readiness probes.
- Empirical VaR/CVaR, factor regression, scenario distributions, walk-forward folds, parameterized GARCH(1,1) forecast.
- Dedicated industrial smoke tests, expanded REST endpoints.

---

# AlgoTrader — Intelligence + Quantitative Research (.NET 8)

**Status: substantial executable research implementation; NOT production-ready and NOT a complete autonomous trading platform.** The repository extends the original prototype with numerical quantitative models, an event study, a long-only historical backtester, risk controls, a bounded web research agent and HTTP endpoints. Live trading, broker execution, options calibration surfaces and production security are **not** implemented. Free-tier market-data adapters are available for daily history and weekly Alpha Vantage checks. Do not use this code to trade real money.

## Requirements
- Visual Studio 2022 with .NET 8 SDK, or `dotnet` CLI.
- NuGet connectivity for the SQLite/EF adapter and hosting dependencies.
- No paid APIs required for the numerical modules or smoke tests.
- Optional `OPENAI_API_KEY` for extraction; optional `BRAVE_API_KEY` for Brave search. Configure `FRED_API_KEY` for FRED, `TWELVEDATA_API_KEY` and Alpaca's `ALPACA_API_KEY_ID`/`ALPACA_API_SECRET_KEY` for daily history, and `ALPHAVANTAGE_API_KEY` for weekly Alpha Vantage checks.

## Build and test
```powershell
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln -c Release
dotnet run --project tests/Unit/AlgoTrader.Quant.SmokeTests
dotnet run --project src/AlgoTrader.Host
```
Open http://localhost:5080 if configured with the `ASPNETCORE_URLS=http://localhost:5080` environment variable; otherwise use the address printed by ASP.NET Core.

Swagger UI is available at `/swagger` in the Development environment. Select **Authorize**, enter the exact value configured in `ALGOTRADER_ADMIN_TOKEN` (without a `Bearer` prefix), then use **Try it out**. Swagger sends it as `X-Admin-Token`.

**Validation note:** compiled verification comes from GitHub CI. Local sandbox SDK process-metadata failures are documented separately; they do not invalidate the successful GitHub build. See the audit for the precise verification boundary.

## Modules
- **Domain**: source documents and observations.
- **Application**: research pipeline, bounded multi-query agent, budget interfaces.
- **Infrastructure**: external HTTP/model/extraction adapters and analysis support, without SQLite/EF dependencies. Concrete persistence belongs to the explicit adapters; runtime/legacy storage coupling is documented in the audit.
- **Quant**: sample covariance, returns, Sharpe, drawdown, CAPM OLS, Black–Scholes European call/put with continuous dividend yield and Greeks, implied volatility via bisection, long-only Markowitz projected-gradient optimization, abnormal-return event study.
- **Trading**: daily moving-average and momentum strategies, next-open execution backtester with transaction costs, fractional units, cash and position limits, drawdown stop.
- **Hosting and business APIs**: common DI/logging/authentication/health plus Data, Analysis, Research and Trading endpoint modules. Every business `/api/*` route requires `ALGOTRADER_ADMIN_TOKEN` in the `X-Admin-Token` header. Health is public; Benchmark has its own pipeline. Host remains a compatibility entry point.
- **Quant.SmokeTests**: executable numerical reference checks, no external testing dependencies.

## API examples

`POST /api/quant/black-scholes`
```json
{"isCall":true,"spot":100,"strike":100,"years":1,"rate":0.05,"volatility":0.2,"dividendYield":0}
```

`POST /api/quant/markowitz`
```json
{"expectedReturns":[0.08,0.12],"covariance":[[0.04,0.01],[0.01,0.09]],"riskAversion":3}
```

`POST /api/quant/capm`
```json
{"assetReturns":[0.02,-0.01,0.03,0.01],"marketReturns":[0.01,-0.02,0.02,0.005],"annualRiskFreeRate":0.03}
```

`POST /api/quant/event-study`
```json
{"assetReturns":[0.02,0.01,0.03],"benchmarkReturns":[0.01,0.01,0.01],"alpha":0,"beta":1}
```

`POST /api/backtest`: provide a chronological `bars` array of `{date,open,high,low,close,volume}`, `strategy` = `sma` or `momentum`, plus optional settings. For `momentum`, `fast` is the lookback length. The signal is based only on **previous day's close** and fills at the next bar's open.

`POST /api/research/run?topic=monetary%20policy`: requires `Research__Enabled=true` and the `X-Admin-Token` header matching `ALGOTRADER_ADMIN_TOKEN`. All `/api/*` routes require this token; `/health/live` and `/health/ready` remain public for monitoring. Research is intentionally disabled until explicitly activated.

## Research limits and provenance
- The agent performs at most 3 query variants and 10 new documents per run, with no broker execution.
- Search via RSS is not semantic Web search. For Brave, configure `Research__SearchProvider=brave` and `BRAVE_API_KEY`.
- The fetcher allowlists only a few official domains and rejects redirects; it does not fetch arbitrary search hits. It supports HTML/text only, not PDF.
- The LLM extracts only observations whose quoted evidence appears verbatim in the downloaded text. This does not guarantee factual correctness or source independence.
- Research results are timestamped when first seen; there is no historical point-in-time reconstruction.
- Research agent query expansion is **rule-based**, not LLM-generated. There is no general-purpose autonomous planner or claim-verification graph yet.

## Budget caveats
The SQLite budget guard reserves funds atomically with `BEGIN IMMEDIATE` and retains unknown-cost reservations after failures. Search charges use a conservative fixed **accounting estimate**, not reconciled provider billing. The extraction reserves $0.03 and uses reported token usage, but model price, taxes, exchange rates, internal tool calls, provider limits and timeouts must be checked separately. A local guard **cannot guarantee a hard external billing cap**. Keep API account limits and separate credentials enabled.

## Quant model assumptions and limitations
- Markowitz: arithmetic expected returns, covariance supplied by user, no shorting, full investment, no turnover, transaction costs, sector constraints or robust covariance estimation; projected gradient solves a convex problem if covariance is positive semidefinite. Regularize empirical covariance before optimization.
- CAPM: simple OLS alpha/beta on aligned periodic returns, arithmetic annualization of expected market return; not an econometric production model.
- Black–Scholes: European vanilla options, constant volatility/rates/dividend yield, no American exercise, discrete dividends, implied volatility surface or market microstructure.
- Backtester: single asset, daily bars, long-only, no leverage, no corporate actions, no financing, no market holidays, no partial order book fills, no tax, no data-quality verification. Uses fractional units and executes at next open with bps costs; it is not a live execution engine.
- Event study: abnormal returns vs supplied alpha/beta; estimation window and event window selection remain caller responsibility.
- **No demonstrated trading alpha or profits**. Any statistical signal needs point-in-time data, walk-forward validation and out-of-sample evaluation.

## Next engineering milestones
1. Build/run tests locally and pin dependency versions.
2. Add official Fed/ECB archives, HTML parsers and full provenance/versioned documents.
3. Add historical market data adapters with adjusted/unadjusted series and corporate actions.
4. Build a verified macro event taxonomy and calibrated probability models.
5. Add portfolio backtesting with walk-forward splits, realistic broker simulator and order/risk persistence.
6. Add authentication, secrets manager, observability, backup, budget reconciliation and security testing before deployment.

## Historical Event Intelligence (extension)

New projects: `AlgoTrader.HistoricalIntelligence` and `AlgoTrader.Historical.SmokeTests`.

### Capabilities
- Persist verified historical events, daily/weekly closing prices and event contexts in SQLite.
- Join market observations on **exact matching timestamps**, using the **last price before the information became known**. Compute actual, benchmark and abnormal returns over 1/N **trading bars**.
- Find nearest historical analogs using normalized macro-context distances and market regimes; normalize similarity weights.
- Forecast weighted conditional abnormal-return distribution (mean, standard deviation, empirical 5/50/95 percentiles). Requires at least 3 analogs with outcomes.
- Query and ingest data through `/api/historical/*`. Writes require `ALGOTRADER_ADMIN_TOKEN` in the `X-Admin-Token` header. Research costs remain disabled by default.

### Examples
`POST /api/historical/events`: `{ "id":"fed-2022-03","category":"rate_hike","region":"US","occurredAt":"2022-03-16T18:00:00Z","firstKnownAt":"2022-03-16T18:00:00Z","severity":0.25,"surprise":0,"sourceUrl":"https://www.federalreserve.gov/","description":"Illustrative event: replace with verified source" }`

`POST /api/historical/bars`: `[ { "symbol":"SPY", "timestamp":"2022-03-15T20:00:00Z", "close":426.17 } ]` (illustrative price, **not verified**).

`POST /api/historical/contexts`: `{ "eventId":"fed-2022-03","inflation":7.9,"policyRate":0.25,"volatility":30,"expectedProbability":0.9,"regime":"tightening" }` (illustrative only).

`POST /api/historical/impacts`: provide an `event`, `assetBars`, `benchmarkBars`, and `horizons:[1,5,20]` with optional alpha/beta.

`POST /api/historical/forecast`: provide `symbol`, `category`, `horizonBars`, `asOf`, `target` (macro context), `historicalImpacts` (previously computed outcome labels) and optional `maxAnalogs`. **Do not include outcomes after `asOf`**.

### Limitations / required next steps
This extension implements actual temporal joining, event studies, SQLite persistence, nearest-analog matching and scenario distribution calculations. It does **not** yet automatically download decades of verified market quotes, reconstruct historical consensus/vintages, estimate calibrated future-event probabilities, or independently establish trading alpha. Caller must provide legally sourced and adjusted prices, correct market calendars, vetted event timestamps and as-of-safe macro features. The endpoint accepts precomputed outcomes, so production code must add an explicit label-availability timestamp and enforce as-of constraints server-side to eliminate leakage. Every `/api/*` route now requires the operator token; health probes remain unauthenticated. These are research tools, not trading advice or a production trading system.

Run `dotnet run --project tests/Unit/AlgoTrader.Historical.SmokeTests` after restoring packages. The reviewed PR #20 code was compiled and tested by GitHub CI; see the current audit for scope and limitations.


## v3 — Multi-strategy engine

See [docs/STRATEGY_ENGINE.md](docs/STRATEGY_ENGINE.md) for architecture, API examples, limits and smoke tests. The strategy registry, capital-weighted coordinator, and multi-asset next-open backtester are implemented in `AlgoTrader.Trading`.


## V4 — strategy lifecycle, trusted plugins and paper execution

- `StrategyConfigurationStore`: persistent named configurations in SQLite, `GET/PUT /api/strategy-configurations/{id}`; writes require `ALGOTRADER_ADMIN_TOKEN`.
- `EventDrivenStateMachine`: defensive exit, hysteresis and incremental reentry, persisted via `PositionStateStore`. API `POST /api/strategy-state/{portfolio}/{symbol}` with `{ "riskProbability": 0.2, "asOf": "2026-10-09T12:00:00Z" }`. **This state API is not yet automatically wired into the multi-strategy backtester**.
- `TrustedStrategyPluginLoader`: discovers parameterless `IPortfolioStrategy` implementations from local `plugins/*.dll` only if a SHA-256 hash is explicitly approved in `StrategyPlugins:ApprovedSha256:{filename}`. **Trusted assemblies run in-process with full privileges; no sandbox.** Do not load untrusted plugins.
- `PaperTradingBroker`: in-memory long-only paper orders with quote provider, limit checks, cash checks, duplicate client-order IDs and position accounting. State is **not durable** and quotes must be supplied by the caller.
- `DisabledLiveBroker`: intentionally refuses all real trades. **No live broker connectivity is implemented**; broker-specific auth, order reconciliation, market hours, corporate actions and safeguards require further work.
- No automatic trading is triggered by the API; strategy output remains advisory until an explicitly configured execution workflow is added.

### Verification
Run `dotnet restore AlgoTrader.sln && dotnet build AlgoTrader.sln` on a machine with .NET 8 installed. Then run the smoke tests. This environment may not include the .NET SDK; compilation is not claimed without it.

## V6: Market, macro and geopolitical news connectors

See [`docs/DATA_PREDICTION_V6.md`](docs/DATA_PREDICTION_V6.md) for new Alpha Vantage daily OHLCV, FRED latest-revision macro series, GDELT news candidate ingestion, automatic opt-in synchronization, and a benchmark-adjusted empirical event-impact prediction endpoint. **This is not a calibrated probability-of-future-event model.** Research/data sync are disabled by default. Do not use for live trades without independent verification and tests.


## v7 — AI Prediction
See `docs/AI_PREDICTION_V7.md` for the new training/inference API, validation guards, model persistence and remaining limitations.

## V8 — Historical Training and Walk-Forward Validation
See `docs/HISTORICAL_TRAINING_V8.md` for real-data import, point-in-time validation, four case protocols and the 500-asset limit. Real historical model training has **not** been executed or validated.

## v9: Unsupervised discovery
See `docs/UNSUPERVISED_DISCOVERY_V9.md` for generic market-shock discovery and historical precursor association without hard-coded crisis labels.


## v10: unsupervised discovery + chronological learning

See `docs/DISCOVERY_LEARNING_V10.md` for Phase A retrospective investigations, Phase B out-of-sample walk-forward validation, JSON runner and methodological limits.


## v11 — Free historical documentary archives

Bounded GDELT daily historical event metadata importer and Common Crawl CDXJ capture lookup are implemented as operator-controlled adapters. See `docs/FREE_HISTORICAL_ARCHIVES_V11.md`. Neither provides licensed full Reuters article text or guarantees point-in-time historical fidelity.

## v13 configurable cost controls
See `docs/COST_CONTROLS_V13.md` for 10,000 monthly OpenAI document attempts, lexical prefilter, and configurable 20-asset universe.
