# Operations Guide

## Configuration and run modes

The host reads `src/AlgoTrader.Host/appsettings.json`, environment variables, and ASP.NET Core environment settings. Use double underscores for nested keys such as `Research__Enabled=false` and `Research__MonthlyBudgetUsd=20`. Keep secrets in the deployment secret store, never committed JSON. Settings are loaded at startup; restart after changing them.

Research, the public data hub, and strategy plugins are disabled or opt-in by default. Keep the host on a trusted network because several quantitative endpoints do not require authentication.

## Health and observability

- `/health/live`: process liveness.
- `/health/ready`: SQLite reachability and daily/monthly budget state.
- `/api/telemetry/research`: process-local completed-run, document, extraction, skip, and duration totals.
- `AlgoTrader.Research` Meter and ActivitySource: standard .NET instrumentation sources for a deployment-selected OpenTelemetry exporter.

Configure alerting against health status and JSON. No outbound OpenAI probe is included; readiness must not cause paid requests or depend on optional third-party availability.

## SQLite backup and recovery

AlgoTrader currently uses separate SQLite files for distinct workloads. Treat each configured database path and its associated files as one recovery set. For a consistent backup, stop the host or use SQLite online backup while it is running:

    sqlite3 data/algointelligence.db ".backup 'backup/algointelligence.db'"
    sqlite3 data/algtrader-industrial.db ".backup 'backup/algtrader-industrial.db'"

Repeat for every active database. Do not copy only the main `.db` file from a running WAL database; use the SQLite backup command or stop the app first. Store backups separately, encrypt where required, and periodically restore into an isolated directory and run smoke/integration tests.

Automated retention, off-site replication, and a tested recovery-time objective are not configured in the repository; define these with the deployment storage owner.

## Scaling and model operations

SQLite budget reservations use an immediate write transaction. Concurrent instances must share storage that correctly supports SQLite locking; local files on a single host are the supported topology. Do not assume a network filesystem or multiple hosts preserve the same guarantees.

Research model versions include model name, extraction contract, token cap, and prompt hash, so prompt/model changes do not silently reuse cached results. Discovery learning uses chronological folds, per-fold cutoffs, embargo, and point-in-time checks. It does not automatically promote models or prove profitable performance.

PostgreSQL/HA, Redis locking, MLflow registry, and Feast feature store require deployment ownership, migration/backfill plans, credentials, and topology choices. No such services are configured. Revisit them when deployment requirements are defined instead of adding empty adapters.
