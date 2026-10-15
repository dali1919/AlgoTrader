# ADR 0012: Initialize selected persistence owners

## Problem

PR #22's first extraction left two composition gaps. Document collection and replay resolved IDocumentCollectionStore, while journal/raw HTTP endpoints resolved independently constructed SQLite ingestion/provenance stores. Replacing the collection scope could therefore make an imported run invisible to its HTTP endpoints. Host startup also constructed additional SQLite collection/archive instances and performed EF/bootstrap/migration work independently of selected ports. Registration itself opened databases.

## Decision

The composition root selects defaults without opening databases. HostApplicationInitializer calls selected persistence contracts only; SQL, EF schema creation, PRAGMAs and legacy migration remain inside SQLite adapters.

- The unkeyed IDocumentCollectionStore is the primary News workflow scope. Its default resolves the keyed News registration. IDocumentIngestionStore and IDocumentProvenanceStore are aliases of its Ingestion and Provenance properties. Replace the whole scope to preserve coherent journal/provenance/projection transactions; independently replacing those endpoint aliases is not a supported collection substitution mechanism.
- Macro, Equity and Risk document scopes are registered and initialized by domain key. Startup initializes the primary unkeyed News scope rather than separately resolving a second keyed News instance. Both an explicit unkeyed primary scope and a keyed News replacement therefore work.
- IResearchArchive follows the same primary News/default-key convention, with independently selectable Macro, Equity and Risk scopes. The default News archive retains its configured cross-domain read connections. Startup resolves these scopes instead of constructing archives from physical paths.
- SqliteSpecialistPersistenceProvider owns optional legacy specialist migration, its native schemas, Risk EF baseline and the additive market-history transfer. The root passes the legacy connection only to its default SQLite provider. A selected ISpecialistPersistenceProvider initializes its own stores and does not trigger the default provider's migration/bootstrap.
- ITradingStoreInitializer selects Trading metadata/outbox initialization. Its default SqliteTradingStoreInitializer uses the configured EF factory and preserves the baseline bootstrap and WAL/busy-timeout settings. Trading order HTTP contracts remain a separate abstraction task.
- IRepository, IMonthlyDocumentQuota and IHistoricalStore initialize through their selected ports. Their defaults use TryAdd; the default budget alias shares the selected repository when it implements IBudgetGuard, otherwise an explicit budget adapter is required; the historical factory is lazy, allowing a pre-registered adapter to own its configuration. Registration no longer initializes repositories/historical stores or runs legacy migration.

Startup still initializes the shared set of stores for all business applications. Per-application startup isolation (A03), migration/job leases (A04), and orders/quota presentation coupling remain separate work. Replacing ISpecialistPersistenceProvider alone still does not replace unrelated platform/workflow ports. An alternate backend must select the complete set it owns and preserve transaction, idempotency and temporal guarantees.

## Verification

Before the correction, four real-host regression cases failed: keyed/unkeyed News substitutions returned HTTP 404 for an imported run; replaced domain scopes were not initialized; registration created a database before startup.

HostPersistenceSubstitutionTests exercises the real registration, initializer and authenticated HTTP pipeline with real isolated SQLite owners. It imports a retained GDELT archive through the unchanged collector, reads runs/items/raw bytes through HTTP, replays the stored archive, reads the replay through HTTP and verifies the persisted result after reopening the selected owner. Only upstream HTTP is stubbed.

Additional scenarios verify all selected collection/archive scopes receive their schemas without creating the corresponding default schemas, and replacement specialist/Trading/repository/quota/historical owners initialize without default Risk EF bootstrap or legacy specialist copying. Default host startup/restart and market revision/migration regressions remain required. No database IO is mocked and no new SQL migration or package is introduced.

## Subsequent update

ADR 0013 removes the deferred order/quota endpoint coupling. Shared per-business initialization and migration/job coordination remain separate work.
