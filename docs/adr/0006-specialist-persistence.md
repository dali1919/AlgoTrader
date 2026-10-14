# Specialist persistence and isolated SQLite databases

The former industrial database mixed macro vintages, official filings, news captures, market history, snapshots and agent results. Specialist execution now uses a dedicated durable database per domain. Research/budget and execution metadata retain their existing platform databases.

## Dependency boundaries

- `AlgoTrader.Persistence.Common`: provider factory, scope selection and cross-domain read routers; no database driver.
- `AlgoTrader.Persistence.Macro`, `.Equity`, `.News`, `.Risk`: provider-independent source/write contracts and typed persistence scopes. News and Risk execution depend on cache/feature interfaces.
- `AlgoTrader.Persistence.Macro.Sqlite`, `.Equity.Sqlite`, `.News.Sqlite`, `.Risk.Sqlite`: the corresponding concrete source stores. Risk owns market revisions, instrument/catalog mappings and calendars.
- `AlgoTrader.Persistence.Sqlite.Common`: immutable contracts/snapshots, raw captures, extraction versions, manifests, payload codecs and checksum-guarded migrations.
- `AlgoTrader.Persistence.Historical.Sqlite`: historical documents, projections, event evidence and training datasets. It reuses documentary and News/Risk adapters to verify retained evidence.
- `AlgoTrader.Persistence.Research.Sqlite`: shared research budget, document quota and extraction cache.
- `AlgoTrader.Persistence.Trading.Sqlite`: EF trading entities, repository, bootstrap, health check and outbox dispatcher.
- `AlgoTrader.Persistence.Sqlite`: concrete provider composition, specialist routing readers, source-proof verification and legacy specialist migration. The host references and registers this adapter.
- `AlgoTrader.Ingestion.Sqlite`: archive/SEC ingestion coordination that uses concrete transactional persistence; it reuses the general infrastructure PDF extractor.
- `Infrastructure`: HTTP, extraction and analysis services. It has no SQLite/EF packages or references to storage adapters. Existing public namespaces are preserved for source compatibility; assembly/project ownership determines the dependency boundary.

The host registers `ISpecialistPersistenceProvider` through dependency injection with `TryAddSingleton`. A different implementation can be registered before host composition. Every perimeter consumes contracts resolved for its explicit `PersistenceDomain`; no SQLite connection or transaction appears in the five provider-independent persistence projects. SQLite remains the implemented adapter. An unregistered provider name fails explicitly.

## Databases and routing

Audit qualification (14 October 2026): domain adapter ownership does not yet match every active writer. The shared AdoMarketBarRepository/market synchronizer remains wired to the industrial database while specialist Risk reads use risk.db. One-time migration is not ongoing replication. See [audit A01](../ARCHITECTURE_AUDIT_2026-10-14.md). Platform research/industrial stores also retain active duties; the four specialist files are not the complete deployment inventory.

Defaults, beside `Research:DatabasePath`:

| Domain | Database | Primary inputs | Local analysis data |
| --- | --- | --- | --- |
| Macro | `macro.db` | FRED/ALFRED vintages and Fed documents | contexts, frozen manifests, results |
| Equity | `equity.db` | SEC captures, filings and financial facts | contexts, frozen manifests, results |
| News | `news.db` | GDELT/Common Crawl events, documents and candidates | contexts, frozen manifests, results, model claims/cache |
| Risk | `risk.db` | market observations, instrument catalog and calendars | contexts, frozen manifests, results, risk features |

Override a path with `Persistence:<Domain>:DatabasePath`, including `Persistence:Risk:DatabasePath`. Relative paths resolve from the host working directory. `Persistence:Provider` defaults to `Sqlite`. Four distinct durable paths are required, separate from the platform databases. Path aliases are checked; a durable identity record prevents an already claimed database being opened for another specialist. SQLite-specific connection construction is confined to adapter composition.

Macro and Equity runners explicitly choose their persistence scope. News and Risk agents receive their own stores from DI. Source endpoints route by source family. The snapshot API infers only supported homogeneous specialist input sets. Ambiguous/mixed inputs are rejected rather than silently assigned to a database. Global result/snapshot readers detect conflicting IDs. Documentary reads resolve the owning store and check conflicts. Legacy discovery reads a bounded union of documentary archives through application code, preserving deterministic order and rejecting conflicting document identities.

## Integrity and temporal semantics

Each specialist retains its own checksum/version migration ledger, immutable workflow/context/result records, input manifests and local foreign keys. Freezing keeps a local write reservation while a separate deferred read transaction verifies that same database's native versions and proof. The verifier is an injected port in the shared snapshot implementation. There is no distributed write transaction and no cross-database foreign key.

Version IDs, source hashes, availability and local observation timestamps are unchanged. Strict observed-as-of checks and historical reconstruction retain their different eligibility rules. Requests with the same key and different content fail; retries use existing immutable outcomes. A missing source or incompatible local parent fails closed. Cross-domain aggregation and parent-result exchange belong to PR E and are not implemented here.

## Legacy upgrade

At startup, if the former `algtrader-industrial.db` exists, missing specialist databases are prepared through SQLite backup into temporary sibling files. Each copy retains its domain's source tables, contracts and required provenance; other source domains are removed only from the temporary copy. Agent results/runs are filtered by domain. Shared legacy documentary proof is retained in documentary copies to preserve extraction IDs and verifiable raw evidence. Subsequent collection writes only to the owning specialist.

An integrity check and foreign-key check must pass before each file is published with a non-overwriting move. An existing target is never replaced, and the original database is never modified by the migration. Completed files are reused on restart. An unresolved cross-domain parent dependency blocks migration instead of weakening foreign keys. Run the upgrade with the previous host stopped. Keep the original database as the rollback source; moving back to the previous release restores its original connection paths. Do not delete it or replay network feeders merely to populate the split stores.

## Verification

The integration suite covers distinct databases, local source/snapshot/result writes, immutable request keys, restart replay, retained vintage identity/timestamps and idempotent legacy copying. Architecture tests reject storage driver dependencies in provider-independent projects and reject SQLite/EF source imports, provider packages and adapter project references in general Infrastructure. Existing native-source, corruption, as-of, extraction, agent, host startup/restart and coverage gates remain enabled. This additional assembly separation changes neither database paths nor schema/migration behavior.

Local validation also covers Release/Debug builds with warnings as errors, startup/restart and bounded logging, the full integration/unit/architecture suites, and the ingestion suite under UTC. This sandbox's VSTest host fails while reading virtual process metadata; tests are executed with NUnit's assembly runner and the installed framework versions instead. The repository's normal CI test and coverage gates are unchanged and must run on the published PR.
