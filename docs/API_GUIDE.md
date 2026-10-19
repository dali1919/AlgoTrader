# AlgoTrader API Guide

> Data qualification: see [Lot 1/Lot 2 status](certification/README.md). Successful endpoint calls, bootstrap counters and HTTP startup checks do not certify every returned dataset. The accepted Windows reference campaign includes actual authenticated reads after recovery.

Current routing: Data, Analysis, Research and Trading APIs expose their own endpoint libraries; Composite Host preserves all existing URLs. Common operational routes remain shared. See [business API ownership](HOST_MVC_STRUCTURE.md) and [current audit](ARCHITECTURE_AUDIT_2026-10-14.md). Benchmark is a separate provider-check API without the shared business token middleware.

The host exposes quantitative research, backtesting, historical data, and operational endpoints. It is a research application; live broker execution is not enabled.

## Local development

Run `dotnet restore AlgoTrader.sln` and `dotnet run --project src/AlgoTrader.Host`. In Development, open `/swagger` for generated API docs or `/swagger/v1/swagger.json` for OpenAPI. Swagger is disabled outside Development.

## Operations

- `GET /health/live` confirms the process is serving requests.
- `GET /health/ready` checks trading SQLite reachability and research budget. JSON reports degraded at 80% use and unhealthy at exhaustion or invalid limits.
- `GET /api/version` returns assembly version, optional `GIT_COMMIT`, and runtime framework.
- `GET /api/telemetry/research` returns process-local run, document, extraction, skip, and duration totals. Totals reset on restart. The AlgoTrader.Research Meter and ActivitySource can be consumed by an OpenTelemetry exporter.

## Quantitative endpoints

`POST /api/quant/black-scholes` accepts JSON such as:

    {"isCall":true,"spot":100,"strike":100,"years":1,"rate":0.05,"volatility":0.2,"dividendYield":0}

`POST /api/backtest` accepts chronological bars, strategy `sma` or `momentum`, initial capital, costs, and risk limits. Signals use prior close and execute at the next bar open. `POST /api/quant/walk-forward` creates chronological folds with an embargo. Historical discovery training is point-in-time filtered; see [Temporal validation ADR](adr/0001-temporal-validation.md).

## Research and access controls

The RSS provider reads Federal Reserve feeds and the ECB press feed. A query scoped with `site:ecb.europa.eu` or `site:federalreserve.gov` selects that institution's feed; a general query samples all configured feeds. RSS is a bounded feed reader, not a semantic web search engine.

Every `/api/*` endpoint requires `ALGOTRADER_ADMIN_TOKEN` in the `X-Admin-Token` header. `/health/live` and `/health/ready` remain available without authentication for monitoring. `POST /api/research/run?topic=...` additionally requires `Research:Enabled=true`. Set a strong token through the process environment or a secrets manager; do not expose it in source control or logs. The shared token is suitable for a trusted internal deployment behind HTTPS, not a substitute for user-level identity, RBAC, or network controls.

Optional environment variables: `OPENAI_API_KEY` for paid extraction, `BRAVE_API_KEY` for Brave search, `ALGOTRADER_ADMIN_TOKEN` for all API routes, and `GIT_COMMIT` for release metadata. See [Operations Guide](OPERATIONS.md) and the [README](../README.md).

## Archives News initial loads

See [Archives News initial loads](ARCHIVE_NEWS_LOADS.md) for durable GDELT batches, Common Crawl historical selection/pagination, queue retry policy, and the new Common Crawl lookup response envelope.

## Fed document qualification and discovery

See [Fed documents: BA09 and BA10](FED_DOCUMENTS_ACCEPTANCE.md) for PDF image qualification, profile upgrades, the Fed/federated version catalogs, persistent quality diagnostics and scoped exact reads.

See [initial-load qualification](INITIAL_LOAD_QUALIFICATION.md) for the BA01–BA11 validation matrix, Q01–Q03 revision/recovery tests, live-source evidence and the Fed coverage response fields.
