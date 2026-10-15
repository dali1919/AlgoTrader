# Architecture audit — 14 October 2026

## Scope and conclusion

Reviewed the actual project graph, Host composition, business API boundaries, persistence routing, document payload/read paths, specialist analysis and historical-research paths on PR #20 commit `8e2d37919f5ef17489b7a9656d25dd2c55a6ee83`. PR #20 was open at audit time; master remained on merged PR #19 (`f457a762e1d3c69169f48f3bbdd7c33cf92fc8d2`). Findings describe the reviewed branch, not an already deployed production system.

AlgoTrader is a modular .NET 8 financial research platform with four executable business APIs and domain-specific SQLite stores. The separation of HTTP routes and background workers is verified. It is not yet an independently owned microservice/data topology: shared composition registers and initializes all stores, and several research/storage dependencies remain concrete.

The most urgent corrections are market-data write/read ownership and point-in-time reads in legacy discovery. A green CI is evidence for the tested workflows; it does not establish those untested financial guarantees, operational HA or profitable strategies.

## Evidence and validation boundary

- Read source and project/configuration files; no feeder replay, paid model call, data purge or production migration was performed.
- Reused the latest GitHub CI evidence: all five workflows passed; Release/Debug builds, 563 NUnit tests across eight discovered projects, additional architecture/smoke/acceptance checks, compatibility startup/restart and all four API startup/restart/route-isolation checks.
- Production coverage: 9939/11152 (89.1%); changed production coverage: 3685/4183 (88.1%). These measurements belong to the code commit above.
- No behavior or SQL changed in this documentation audit. Existing validated tests were not rerun locally. No profitability, stress/load, multi-process migration, broker or disaster-recovery certification is claimed.
- Inventory: 43 production projects under `src`, 15 projects under `tests` (including shared test support), and two tool executables. Solution folders organize the IDE; project files remain at their existing repository paths.

## Positive findings

| Area | Verified architecture/property | Qualification |
| --- | --- | --- |
| Business APIs | Data, Analysis, Research and Trading have independent entry points and endpoint libraries | Common hosting/services/data dependencies are still shared |
| HTTP isolation | Explicit MVC application parts restrict business routes; authenticated foreign routes return 404 in startup checks | Common operational routes remain available |
| Worker isolation | DataHubWorker only in Data, ResearchWorker only in Research, OutboxDispatcher only in Trading; Composite retains all | Enabled flags and deployment discipline still matter |
| Core dependencies | Domain has no project dependency; specialist logic and persistence contracts have no SQLite package | SQL still exists outside adapters in some older modules |
| General Infrastructure | No SQLite/EF packages, provider references or source imports | Ingestion and runtime modules still directly use concrete stores |
| Native sources | Immutable source versions, provenance, hashes, native IDs and declared availability/observation times | Provider provenance does not prove every upstream historical timestamp |
| Verified analysis | Frozen manifests and checksum/availability checks precede persisted results | Legacy research endpoints do not universally use this path |
| Documents | Full text stored inline or as database payloads, identity/gzip codecs, sizes/hashes checked when read | GDELT event metadata is not article text; completeness must be checked |
| Budget/idempotency | Shared persistent reservations/quotas and immutable request-key conflicts | Not a global scheduler or a complete exactly-once guarantee |
| Order groundwork | Order intent/outbox commit together; dispatcher records internal handling | No live broker acknowledgment/reconciliation |
| Engineering gates | Warnings-as-errors, architecture tests, isolated integration databases, coverage/format/startup checks | Passing tests prove their assertions, not all deployment properties |

## Findings and recommended acceptance criteria

Remediation update: PR #20 subsequently implements A01 canonical Risk market routing and an additive legacy market-version transfer, plus A02 revision-aware stored market reads with a strict default and explicit reconstruction. The original findings below describe the audited 8e2d379 snapshot and are retained as evidence. See [ADR 0008](adr/0008-risk-market-routing-and-revision-aware-research.md) for changed contracts, regression evidence and the remaining market-only temporal qualification. PR #21 subsequently implements versioned aggregation with retained parent lineage and scoring policy (ADR 0009). The A06 first increment extracts market, discovery/archive, prediction and strategy-state storage behind injected ports (ADR 0010); ADR 0011 completes Data.Runtime documentary/macro extraction through scoped collection contracts, preserving joint projection/version/journal writes. A03–A08 still require their remaining acceptance work.

Priority: P1 = correctness blocker for the affected financial workflow; P2 = important operational/architectural risk; P3 = maintainability or maturity gap. These are engineering priorities, not quantified loss estimates.

### A01 — P1: market writes and specialist Risk reads have different database owners

**Confirmed wiring:** `Hosting/HostServiceRegistration.RegisterAsync` passes `legacyConnection` to `RegisterPlatformServicesAsync`, which constructs `AdoMarketBarRepository` against `algtrader-industrial.db`. `RegisterDataHubProviders` gives that repository to `MarketHistorySynchronizer`; `MarketDataController` also writes through it. `AdoMarketBarRepository` appends its revision journal in the same connection. The specialist provider constructs `SqliteMarketObservationReader` against `risk.db` instead.

**Implication (inference from this wiring):** new bars/revisions can be visible to ingestion/legacy reads without becoming visible to specialist Risk. One-time migration copies existing data; it does not continuously replicate later writes. This finding does not assert that a specific user database currently lacks rows.

**Correction:** define one canonical Risk market writer/read path; retain the industrial database for execution metadata only where intended. Make the legacy market path explicitly read-only or migrate it with a documented compatibility strategy. Review purge semantics for projections versus immutable versions.

**Acceptance:** bootstrap into a fresh temporary deployment; write a catalog-backed bar through Data API; resolve the identical native version/hash through Analysis/Risk; restart and repeat. Validate custom database paths and post-migration ongoing ingestion. Assert which database receives each row and that no fallback masks a missing Risk version.

Evidence: `src/AlgoTrader.Hosting/HostServiceRegistration.cs`, `src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs`, `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs`, `src/AlgoTrader.Persistence.Sqlite/SqliteSpecialistPersistenceProvider.cs`.

### A02 — P1: stored discovery reads the mutable latest market projection

**Confirmed path:** `Research.Runtime/DiscoveryOrchestrator.RunFromStoredDataAsync` calls `marketRepository.ReadAsync` with a bar-time cutoff. That repository reads the current `MarketBars` projection. The append-only `ReadRevisionsAsync(knownBy)` and strict native reader exist, but this discovery path does not select revisions by captured/recorded time.

**Implication:** chronological train/validation windows alone cannot prove that a later provider correction was unknown at an earlier cutoff. The affected path must be described as reconstruction until stronger source selection is implemented. The verified specialist path performs stricter availability/hash checks; it must not be conflated with this legacy path.

**Correction:** select and freeze the exact revision set known by the cutoff, with an explicit temporal mode and catalog/calendar versions. Label historical reconstruction separately from strict observed-as-of experiments.

**Acceptance:** store an initial historical bar and a later correction; an earlier strict cutoff must retain the original value or reject unavailable evidence, while a later cutoff may select the correction. Persist the selected source IDs/hashes with the training artifact; verify this through the stored-discovery endpoint, not only repository tests.

Evidence: `src/AlgoTrader.Research.Runtime/DiscoveryOrchestrator.cs`, `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs`, `src/AlgoTrader.Persistence.Risk.Sqlite/MarketRevisionJournal.cs`, `src/AlgoTrader.Persistence.Risk.Sqlite/SqliteMarketObservationReader.cs`.

### A03 — P2: route isolation is stronger than deployment/data isolation

All four APIs call the same registration/initializer. Each initializes specialist, budget, historical/prediction and trading infrastructure. Analysis startup can depend on unrelated stores. Trusted strategy plugin loading is also registered for every profile.

Split composition/initialization by business profile with explicit common dependencies. Add failure-isolation tests: an unrelated unavailable Trading store must not block a read-only Analysis service, except where a declared dependency is required. Restrict plugin loading to the profiles that use it. Keep shared-budget access explicit.

Evidence: `src/AlgoTrader.Hosting/HostServiceRegistration.cs`, `src/AlgoTrader.Hosting/HostApplicationInitializer.cs`, `src/AlgoTrader.Trading/TrustedStrategyPluginLoader.cs`.

### A04 — P2: startup/migration and scheduling are not coordinated across processes

Legacy migration checks for a missing target, stages a backup, checks integrity/FKs and publishes with a non-overwriting move. This safely avoids overwriting, but there is no cross-process migration lease: simultaneous cold starts can both pass the existence check and one can fail publication. The Data hub synchronization semaphore is process-local. Running Composite alongside specialized APIs can duplicate background work.

Define one migration/initialization owner, then start API instances. Add a shared job lease/idempotency contract for repeated collection. Test two processes starting against the same fresh database set and crash recovery during publication; do not assume sequential startup tests prove this.

Evidence: `src/AlgoTrader.Persistence.Sqlite/LegacySpecialistMigration.cs`, `src/AlgoTrader.Data.Runtime/ExternalDataHub.cs`, `src/AlgoTrader.Hosting/BusinessApplicationCatalog.cs`.

### A05 — P2: operator authentication is shared and coarse

The business APIs protect every `/api` path with a shared `X-Admin-Token` comparison; no principal-level authorization, per-business scopes or user audit identity is present in this middleware. Health is public, and readiness includes budget diagnostics. Benchmark.Api has its own pipeline and does not use this shared token middleware.

Before wider access, define identities/scopes, token rotation, rate/body limits, gateway/TLS ownership, destructive endpoint policy and authenticated audit events. Bind Benchmark to a controlled local environment or give it an explicit access policy; provider calls can consume quota. Restrict readiness diagnostics as appropriate. No claim is made about an actual internet exposure.

Evidence: `src/AlgoTrader.Hosting/ApiRequestAuthorization.cs`, `src/AlgoTrader.Hosting/HostApplicationPipeline.cs`, `src/AlgoTrader.Benchmark.Api/Program.cs`.

### A06 — P2: remaining concrete storage dependencies limit provider substitution

The specialist ports/provider are injectable and general Infrastructure is provider-free. However, Data.Runtime, Research.Runtime, MarketData synchronization and portions of Trading/Prediction still directly use SQLite or concrete adapters. Switching the specialist provider does not switch the entire platform database stack. The first A06 increment now injects market, archive/discovery, prediction and strategy-state storage ports and moves their adapters into persistence projects; ADR 0011 adds the remaining Data.Runtime collection and query ports, with atomic commits in adapter projects. The PR #22 follow-up (ADR 0012) also unifies document endpoint aliases with the selected collection owner and initializes selected domain scopes instead of constructing SQLite stores in startup. SQLite-specific migration/EF bootstrap moves into adapters. Composition still selects concrete defaults. ADR 0013 subsequently removes order/quota controller provider dependencies through IOrderStore/TradingOrder and IMonthlyDocumentQuota. ADR 0014 subsequently removes cross-domain archive reconstruction, overwritten port selections, SEC runtime SQL coupling, EF-bound Trading dispatch/readiness and endpoint-to-Hosting references. Profile-specific startup remains A03.

Extract the remaining write/query ports along use-case boundaries; move schema/write details into their adapters. Avoid adding empty provider implementations. Acceptance should substitute one real use-case adapter without modifying its controller/orchestrator, preserve transaction guarantees, and add dependency tests for the intended boundary.

### A07 — P2: document IO is bounded but not constant-memory end to end

Full text is persisted in the database; the payload store compresses or keeps identity bytes and validates hashes/lengths. The write path materializes text/UTF-8/compressed buffers; a stream-returning API does not eliminate these allocations. Default decoded/storage/materialization limits are 512 MiB/128 MiB/64 MiB respectively.

Measure large PDF/WARC ingestion and concurrent readers, with explicit memory/time/body budgets. Prefer bounded streaming writes/chunks if required. Test truncation, decompression-limit failures and cancellation; preserve complete/partial/quarantined states rather than pretending a capped extraction is complete.

Evidence: `src/AlgoTrader.Persistence.Sqlite.Common/DocumentPayloadStore.cs`, `src/AlgoTrader.Persistence.Sqlite.Common/VerifiedDocumentContentReader.cs`, `src/AlgoTrader.Domain/ContentStorageOptions.cs`.

### A08 — P2: multi-store recovery/observability are deployment work

Backups must cover specialist stores plus active platform stores and their version relationships. Independent copies taken during writes do not establish a consistent experiment/recovery manifest. Per-process rolling files and telemetry are useful, but no repository-wide HA, restore drill, global scheduler dashboard or distributed tracing backend is configured.

Define a quiesced backup set or a coordinated snapshot/version manifest, restore validation and measurable RPO/RTO. Use per-application log directories and correlate request/run/source IDs across processes. Add a restore drill using frozen analysis inputs and migration state before relying on unattended deployment.

### A09 — P3: analytical capability and aggregation must stay explicit

Macro/Equity implementations are deterministic research agents, not a trained universal forecaster or complete equity valuation engine. News defaults to an offline lexical evidence model with explicit capability warnings. Risk uses quantitative calculations on frozen evidence. The audited snapshot had an Aggregation placeholder. PR #21 now implements manual verified aggregation, with full retained source lineage and scoring policy; see ADR 0009. Model validation does not establish trading alpha.

Document algorithm/profile versions, source coverage, calibration/uncertainty and intended use. Build aggregation only after A01/A02 and ownership contracts are settled. A future aggregation result must reference immutable specialist outputs and enforce compatible cutoffs/scopes/configurations; it must not merely concatenate narratives.

## Recommended implementation order

1. **Data correctness:** A01 canonical market ownership and an ingestion-to-Risk end-to-end test.
2. **Financial reproducibility:** A02 revision-aware research reads, frozen training inputs and temporal labels.
3. **Runtime ownership:** A03/A04 profile-specific initialization, single migration owner and shared job leases.
4. **Operational access/recovery:** A05/A08 authorization boundaries, Benchmark policy, backup/restore and cross-process observability.
5. **Scale/maintainability:** A06/A07 measured storage abstraction and bounded IO, driven by actual workloads.
6. **PR E:** compatible, lineage-preserving aggregation; keep it independent of automatic order execution.

The original audit was documentation-only. The subsequent A01/A02 implementation is recorded in ADR 0008; other findings remain open. No merge is included.
