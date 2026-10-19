# Dependency boundaries and current Clean Architecture

[Current overview](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) describes implemented boundaries, including the selected-provider follow-ups below. The [dated audit](ARCHITECTURE_AUDIT_2026-10-14.md) is historical. [Certification status](certification/README.md) defines the separately accepted Lot 1/Lot 2 scope.

## Enforced boundaries

- Domain has no project dependency.
- Application owns use cases/ports and reusable market/catalog contracts. It depends inward on Domain and pure document processing.
- Macro, Equity, News, Risk and Aggregation specialist logic is separated from storage providers. Aggregation uses a verified runner with isolated immutable lineage and scoring-policy persistence (ADR 0009).
- Persistence.Common/Macro/Equity/News/Risk expose provider-independent contracts and scoped routers; no SQL driver is referenced there.
- General Infrastructure contains external HTTP/model/extraction adapters and analysis support; architecture tests reject SQLite/EF packages, imports and adapter project references.
- Concrete SQLite implementations live in Persistence.*.Sqlite, Persistence.Sqlite.Common and Persistence.Sqlite. Research/Historical/Trading have explicit adapter projects.
- Ingestion.Sqlite contains collection coordination that directly requires concrete transactional stores.
- Data.Runtime and Research.Runtime own former Host operational workflows.
- Hosting owns DI, selected-store initialization orchestration, middleware and common operational controllers. Business endpoint libraries translate HTTP, and four thin executables select their application.
- Compatibility Host references endpoint libraries rather than peer API executables.

Existing namespaces are preserved for source compatibility; a namespace such as AlgoTrader.Infrastructure does not establish the owning assembly. Inspect the project graph/file location.

## Remaining coupling

This is a pragmatic modular architecture, not a fully uniform implementation of Clean Architecture. MarketData synchronization and stored discovery use IMarketBarRepository. Research runtime uses IResearchArchive and IDiscoveryRunStore; model controllers use IPredictionStore and strategy controllers use their state/configuration ports. Their SQLite adapters now live in persistence projects (ADR 0010). Data.Runtime now uses IDocumentCollectionStore, IFedDocumentStore, IDataHubStore and macro/news query ports. Cohesive SQL commits live in Ingestion.Sqlite and persistence adapters (ADR 0011); the HTTP archive fetcher in general Infrastructure depends only on provenance/journal ports. Shared hosting still initializes all scopes in every API. Registration selects default adapters without database IO; startup calls selected ports, including domain-keyed document/archive scopes and a Trading initializer. Endpoint journal/provenance aliases share the primary collection owner. SQLite migrations and EF bootstrap live in adapters (ADR 0012). Order endpoints use IOrderStore and TradingOrder; operational quota reporting uses IMonthlyDocumentQuota (ADR 0013). EF entity mapping and the transactional order/outbox write remain in the SQLite adapter.

Replacing ISpecialistPersistenceProvider changes specialist persistence, not the entire platform storage stack. A future provider migration needs actual ports/adapters for the remaining workflows and explicit transaction/migration semantics; empty placeholder adapters do not achieve this.

Canonical market writes and native market reads now share the configured Risk connection (ADR 0008). Startup transfers retained legacy market revisions without changing their identity or observation times. The industrial database still owns platform and trading persistence; the architecture audit tracks the remaining boundaries.

## Historical and documentary storage

IHistoricalStore is an application port; SqliteHistoricalStore and its SQL live in Persistence.Historical.Sqlite. HistoricalStorage:Provider currently selects SQLite; other values are rejected until registered. The current selection factory is still a concrete bootstrap concern.

Immutable documentary versions/raw captures and inline or encoded database text payloads live in Persistence.Sqlite.Common. Verified readers enforce declared hashes and bounds. Native source readers and snapshots are selected through explicit specialist scopes.

## Testing boundaries

Tests use isolated disposable real SQLite databases for persistence workflows. Architecture checks protect project references and independent business entry points. Integration checks validate MVC discovery, controller DI and worker selection; CI also starts/restarts each executable and verifies owning/foreign routes.

Keep 80% global and changed-source production coverage gates blocking. Source moves are counted with git --no-renames. Passing coverage is not proof of financial point-in-time correctness: test the source-selection cutoff with revisions and corrections through the actual use case.

## Persistence composition follow-up

ADR 0014 closes the remaining archive federation, explicit DI override, SEC orchestration, Trading backend and endpoint project-reference gaps. Federated archives/content/manifest readers consume selected ports. SEC runtime is provider-free. ITradingPersistence selects matching order, bootstrap, outbox and readiness owners. Business endpoint libraries no longer reference Hosting or any transitive SQLite project; executable APIs remain composition roots. Shared per-business initialization and operational coordination remain separate findings.

ADR 0015 completes selected documentary/collection composition: evidence and exact document reads federate collection-owned ports; SEC import/listing/exact filing reads use the Equity collection owner; DataHub and its default source/query/archive adapters come from the selected specialist provider. Individual port overrides remain independent selections, while a provider replacement supplies its coherent default domain set. Collection initialization includes the existing snapshot schema needed by its readers.

ADR 0016 extends selected-owner composition to analysis verification and Risk persistence. Source owners retain complete proof validation; the selected snapshot backend retains atomic workflow/manifest persistence and immutable replay. Market writes, catalog/calendar state and Risk readers share the selected provider. Documentary copies with contradictory availability are rejected independently of reader order.

ADR 0017 makes research archive federation independent of truncated per-owner samples. IResearchArchive exposes complete lightweight identities and batched exact reads. Federation rejects immutable metadata/content conflicts, samples round-robin by UTC month, counts unique eligible/excluded IDs and hydrates only the global sample. Selected content is checked against the index fingerprint. Alternate archive backends implement these contracts; no cross-owner transaction is implied.
