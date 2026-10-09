# AlgoTrader v5 — engineering and quantitative hardening

## Delivered code vs production readiness

This release is a **production-oriented foundation**, not a certified 24/7 trading system. No live brokerage adapter is enabled. It has not been compiled in the generation environment; run the validation steps below before deployment.

### Persistence
- `TradingDbContext`: EF Core SQLite for instruments, order intents, strategy runs, and transactional outbox.
- `EfTradingRepository.InsertOrderIntentAsync`: unique client order ID + transaction that commits the intent and outbox event together. No broker calls inside a database transaction.
- `AdoMarketBarRepository`: parameterized, prepared `INSERT ... ON CONFLICT` in a single transaction; bounded batches; ordered range queries.
- Industrial data stored in `data/algtrader-industrial.db`, **separate from legacy database**. SQLite WAL, busy timeout. SQLite is a **single-writer** database; scale writes via one writer queue or migrate to PostgreSQL/TimescaleDB. For production, use EF migrations instead of `EnsureCreated` and deploy migrations as a separate controlled job.
- The outbox worker currently acknowledges internal log dispatch only. Do **not** assume messages were delivered to an external queue. Implement broker publisher, durable acknowledgement, poison-message handling, lease/claim and idempotent consumers before distributed deployment.

### Reliability
- `ResilientHttp.GetAsync`: retry bounded GET calls only for 408, 429 and 5xx; honors Retry-After with a cap, exponential backoff + cryptographic jitter, cancellation, and response disposal.
- Structured JSON console logs with trace IDs for unhandled HTTP errors.
- Liveness `/health/live`, readiness `/health/ready` checks database connectivity.
- Cancellation tokens throughout new data paths, `await using` for connections, no `.Result`, `.Wait()`, or blocking locks around asynchronous code.
- Existing research provider adapters remain from v4 and must be migrated to the retry helper. There is **no general exactly-once guarantee** for external effects.

### Quantitative analytics
- Existing: CAPM, Markowitz long-only, Black–Scholes/Greeks/IV, event studies, historical analogs and multi-asset backtesting.
- New: historical empirical VaR/CVaR, annualized volatility, max drawdown, Sharpe; ridge-regularized multi-factor regression; weighted scenario return distribution; purged-by-gap rolling walk-forward folds; parameterized GARCH(1,1) one-step conditional variance forecast.
- Quant calculations are *not* model training pipelines; `Garch11.Forecast` requires independently estimated omega/alpha/beta, and scenarios require defensible input probabilities.
- Never infer alpha from in-sample performance alone. Account for survivorship bias, corporate actions, market calendars, liquidity, market impact, event first-seen time, revised macro data and regime changes.

### Operational controls still required before live trading
1. Broker-specific sandbox certification, order lifecycle/reconciliation, idempotent order submission, exchange calendars, kill switch and pre-trade limits.
2. Dedicated migration pipeline, PostgreSQL high availability, point-in-time backups, restore drills, metrics/alerts, dashboards and runbooks.
3. Distributed outbox with broker acknowledgements, consumer deduplication, retry/dead-letter queues.
4. Secrets vault, TLS, RBAC/OIDC, endpoint rate limiting, network allowlisting and independent security review. Existing admin-token endpoint auth is insufficient for Internet exposure.
5. Load/stress/chaos tests, reproducible build pipeline, static analysis, vulnerability scanning, integration tests with real DB and provider sandbox.
6. Financial model governance: point-in-time datasets, walk-forward and stress tests, calibration, independent review, cost/slippage estimates, monitoring drift.

### Validation commands (Visual Studio 2022, .NET 8 SDK)
```powershell
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln -c Release --no-restore
dotnet run --project tests/AlgoTrader.Quant.SmokeTests
dotnet run --project tests/AlgoTrader.Strategy.SmokeTests
dotnet run --project tests/AlgoTrader.Historical.SmokeTests
dotnet run --project tests/AlgoTrader.Industrial.SmokeTests
dotnet run --project src/AlgoTrader.Host
```
Check `/health/ready`, then test authenticated `POST /api/market/bars/bulk` and readback `GET /api/market/bars/{symbol}?from=...&to=...`.

### Security notes
- Keep API keys in environment variables or a secrets manager, never in source control.
- Research and AI endpoints are not automatically free. Maintain provider-side spending limits in addition to the Budget Guard.
- Dynamic DLL strategies must be trusted: SHA-256 approval is **not a sandbox**. Run untrusted strategy plugins out-of-process.
