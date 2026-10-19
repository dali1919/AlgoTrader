# Operations guide

See [current architecture](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md), [business API structure](HOST_MVC_STRUCTURE.md) and [qualification status](certification/README.md). The dated architecture audit remains a historical baseline.

## Executables and configuration

Run dotnet run --project src/AlgoTrader.Data.Api, Analysis.Api, Research.Api or Trading.Api. Launch profiles use ports 5190, 5191, 5192 and 5193 respectively. AlgoTrader.Host remains the Composite compatibility executable.

Each business publish output includes the shared appsettings defaults. Hosting loads them from the executable directory. Nested environment overrides use double underscores, for example Research__DatabasePath, Research__Enabled and Persistence__Risk__DatabasePath. ASPNETCORE_URLS overrides the JSON default; explicit --urls arguments take precedence. Restart to apply changed settings.

Set ALGOTRADER_ADMIN_TOKEN in the deployment secret store. All business /api routes require X-Admin-Token; health is public. Swagger is enabled in Development. Benchmark.Api does not inherit business API authentication: keep it in a controlled local environment or implement its explicit access policy. Provider checks may consume quotas.

Worker registration is profile-specific: Data performs collection, Research performs research, Trading dispatches the internal outbox, Analysis has no worker. Their existing Enabled flags remain meaningful. Avoid running Composite alongside worker-enabled specialized instances against the same data without scheduling/ownership coordination.

## Databases and upgrade

Inventory the actual configured specialist paths (macro.db, equity.db, news.db, risk.db, aggregation.db), Research:DatabasePath and the still-active algtrader-industrial.db. Research/industrial stores have platform duties beyond budget and migration history. Canonical market writes and native Risk reads now share the configured Risk connection. Startup transfers missing legacy versions/proofs without modifying the source, preserving IDs/hashes/captured dates and rejecting conflicts. Existing Risk projections are not overwritten. Projection-only legacy rows do not gain invented historical availability. See ADR 0008; stop previous writers for transition.

Shared bootstrap currently initializes every scope in each application. For a first upgrade, stop previous writers and designate one migration owner. The legacy migration uses SQLite backup, temporary sibling databases, integrity/FK checks and non-overwriting publication. It preserves the original source but does not coordinate concurrent cold starts or continuously replicate later writes.

Keep the original database for rollback. Do not replay paid/network feeders merely to populate split stores. Validate the migrated source IDs, hashes and expected owning read routes before serving analyses.

## Backup and recovery

Back up every active store as one documented recovery set. With writers stopped, or a coordinated snapshot procedure, use SQLite online backup rather than copying only a live WAL .db file:

    sqlite3 data/macro.db ".backup 'backup/macro.db'"
    sqlite3 data/equity.db ".backup 'backup/equity.db'"
    sqlite3 data/news.db ".backup 'backup/news.db'"
    sqlite3 data/risk.db ".backup 'backup/risk.db'"

Repeat for the aggregation store, configured Research database and active industrial database; these example paths are not a substitute for the configuration inventory. Preserve a manifest of paths, code/schema versions and frozen source/result identities. Independent live copies are not proof of a globally consistent point-in-time set.

Restore into an isolated directory, verify SQLite integrity/FKs and replay frozen reads without network/model calls. The accepted Windows reference deployment used seven inventoried databases plus retained external inputs, WAL market storage, a 900-second maximum backup age and a 300-second recovery/startup/native-verification budget. Measured recovery was 15.9988112 seconds, and three committed writes survived forced termination. See the [certificate/reproduction guide](certification/LOT2_REFERENCE_CERTIFICATE.md). Nonmarket reference stores start empty; these receipts do not qualify an arbitrary deployment or real nonmarket corpus. Automatic off-site retention is not established. Inventory and test the actual deployment before extending the claim.

## Health, logs and budgets

For research-data qualification evidence, retain both `lot5-research-data-certificate` and `recovery-drill-evidence` from the [qualified combined run](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147). The first contains the issued dossier, source fingerprints, production series and portable archive; the second retains the operational certificate, TRX and coverage receipts. Artifacts have configured retention limits, so a workflow URL is not a permanent archive. Verify the original dossier ZIP SHA-256 `87de096b838d9000d9836b8ab837cb74b897a196906c4473febb1dbebc5fac45` before replay. Use [Lot 5 reproduction](certification/LOT5_RESEARCH_DATA.md) and preserve the original executable-source identity; these checks do not replace a recovery test of the actual installation.

/health/live reports process liveness. /health/ready checks the existing database/budget services; it does not certify each feeder's freshness, source completeness, Risk write/read convergence or model correctness. Readiness exposes budget diagnostics, so restrict its network exposure where appropriate.

/api/telemetry/research is process-local. Configure separate Logging__LogDirectory values for independently running applications to avoid confusing shared rolling files. Use request/run/source IDs to correlate logs. Debug/Release levels and bounded rolling-file behavior are documented in LOGGING.md. No central tracing/metrics backend is configured by this repository.

Reservations and document quotas are persistent; keep provider-side limits too. API route isolation does not implement a global scheduler. The Data hub semaphore is process-local; multiple Data/Composite processes can collect concurrently.

## Supported scaling assumptions

Local SQLite files on a controlled host with correct SQLite locking are the current storage topology. WAL and timeouts help concurrency but do not supply multi-host HA, an event bus or distributed transactions. Do not assume arbitrary network filesystems preserve the required guarantees.

Before scaling, implement profile-specific bootstrap, job/migration leases and measured contention/IO limits. Introduce alternative providers only with migration, transaction, point-in-time and recovery acceptance criteria. Manual verified aggregation is implemented; live broker execution remains separate work.
