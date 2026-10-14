# Layer folders and independent business applications

## Result

The solution groups every project under Domain, Application, Infrastructure, Persistence Contracts, Persistence Providers, Presentation, Tests or Tools. These are Visual Studio solution folders; repository paths remain stable for Docker, scripts and existing local checkouts.

The former Host now contains only its compatibility entry point. Its controllers and operational services have moved into explicit assemblies:

| Executable | Business endpoints | Local development port | Background work |
| --- | --- | --- | --- |
| AlgoTrader.Data.Api | ingestion, archives, Fed/macro feeds, market sources, documents and calendars | 5190 | DataHubWorker |
| AlgoTrader.Analysis.Api | Macro, Equity, News and Risk manual analysis and module catalog | 5191 | none |
| AlgoTrader.Research.Api | discovery, historical studies, quant/backtests, predictions, datasets and event validation | 5192 | ResearchWorker |
| AlgoTrader.Trading.Api | orders, strategies, configurations and strategy state | 5193 | OutboxDispatcher |
| AlgoTrader.Host | all existing endpoints for compatibility | existing configuration | all existing workers |

Each business executable references its own endpoint module. MVC application parts are explicitly selected; transitive dependencies do not expose another business application's routes. Version/configuration, monitoring, the homepage, authentication and health endpoints are common. Existing business route URLs remain unchanged on their owning executable and on the compatibility Host.

Data.Runtime owns collection/archive operations; Research.Runtime owns discovery, prediction orchestration and research execution. Hosting.Contracts owns shared requests/options; Hosting owns DI composition, database initialization, logging, middleware and common operational controllers. Existing namespaces remain for source compatibility. No executable references another executable. The compatibility Host references endpoint libraries, not the four APIs.

## Operation

Start an individual application with `dotnet run --project src/AlgoTrader.Data.Api` (or Analysis/Research/Trading). Launch profiles provide the ports above. Set `ALGOTRADER_ADMIN_TOKEN`; API requests require `X-Admin-Token`. Each publish output includes the shared appsettings defaults, loaded from the executable directory. Existing environment-variable overrides still apply, including `ASPNETCORE_URLS`, `Research__DatabasePath`, `Persistence__Macro__DatabasePath` and the other specialist paths.

The APIs can run independently. They reuse the existing shared budget/configuration and specialist database topology, schema initialization and migration rules. This increment does not introduce a gateway, distributed transactions or cross-process orchestration. Point each instance at the intended database paths. Worker registration is restricted by the compiled application selection; worker Enabled flags retain their existing meaning. Analysis never starts collection, research or outbox dispatch.

## Verification

Audit qualification: independent endpoints/workers do not imply independent data access or failure isolation. Shared hosting currently initializes all scopes and loads common strategy registrations for every profile. See [audit A03/A04](../ARCHITECTURE_AUDIT_2026-10-14.md) for profile-specific bootstrap and process-ownership requirements.

Architecture tests check independent entry points, absence of peer API references and layer folders. Integration tests inspect actual MVC discovery, instantiate every selected controller through DI and check the exact background-worker registration per business. The existing compatibility Host HTTP and persistence tests continue to run. CI starts and restarts each compiled business executable offline against isolated temporary databases, requests an authenticated owning route and requires authenticated foreign business routes to return 404. Existing coverage, formatting and Release/Debug gates remain blocking.

The local sandbox SDK fails before compilation while reading process metadata. Local verification covers project references, dependency cycles, solution folder membership, Python regression tests and diff hygiene; compiled and behavioral checks are required on GitHub CI.
