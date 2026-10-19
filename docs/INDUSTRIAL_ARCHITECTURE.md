# Engineering foundation and production-readiness boundary

AlgoTrader is a .NET 8 modular research platform, with independent Data, Analysis, Research and Trading API entry points and a compatibility Host. The combined Lots 1–5 R&D source passed 13 push/pull-request workflow executions, 1,236 NUnit tests and 202 Python tests, with 91.8% global and 100% changed-source C# coverage. The issued research-data dossier composes current temporal/operational controls with the original Windows reference-deployment proof. See [qualification status](certification/README.md) for the exact executable-source identity, evidence and exclusions.

[Current architecture/data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md) contain the current architecture and confirmed limitations.

## Delivered foundation

- Typed specialist source/snapshot/result contracts; immutable versions and checked provenance/hash/temporal metadata.
- Full documentary text stored inline or as encoded database payloads and read with integrity/size checks.
- Separate specialist SQLite scopes plus explicit Historical/Research/Trading adapters.
- EF order intent/outbox transaction and ADO.NET market projections/revision journal.
- Quantitative analytics, backtesting/research validation and deterministic/evidence-based specialist agents.
- Shared budget/quotas/cache, bounded retries for safe reads, protected business APIs, health and bounded logs.
- Independent route/worker ownership and isolated persistence/HTTP integration checks.
- Portable frozen research datasets, dated label purge/pre-test embargo selection, independent retained-market replay and a source-bound scoped qualification dossier.

## Financial and operational limits

- Market writes and native Risk reads share the configured Risk database; startup transfers missing legacy revisions with their retained proofs (ADR 0008, remediation A01).
- Stored discovery selects immutable market revisions under an explicit temporal cutoff and persists the selected proofs. StrictObservedAsOf is the default; HistoricalReconstruction must be explicit (ADR 0008, remediation A02). This guarantee concerns market inputs, not all research sources.
- All business applications share broad initialization/dependencies; multi-process migration and repeated jobs need an explicit owner/lease (A03/A04).
- Shared operator-token authentication has no per-principal business scopes; Benchmark has its own access boundary (A05).
- Selected persistence ports and composition were extended through ADRs 0010–0017. Alternative adapters still require complete transaction, migration and recovery acceptance; a provider contract alone is not qualification.
- Large-document memory/load behavior remains a separate operational concern. Complete backup/restore manifests and measured recovery are validated for the Windows market reference deployment; other real corpora and installations require their own evidence.
- Manual verified aggregation is implemented (ADR 0009). No live broker acknowledgments, reconciliation, certified order gateway or independently established trading performance is provided.

## Verification and deployment

Use the repository's existing GitHub CI as the compiled verification reference. Restore/build both configurations with warnings as errors; retain architecture, isolated database, temporal-boundary and startup checks. Keep both 80% coverage gates unchanged.

Start one controlled deployment mode: Composite for compatibility, or business APIs with explicit worker/database ownership. Stop writers before the first legacy upgrade unless a coordinated migration process has been implemented. Define access/TLS, provider quotas, backup/restore, RPO/RTO and monitoring ownership before unattended operation.

See [operations](OPERATIONS.md). A green CI is an engineering checkpoint, not an HA, financial correctness or broker-execution certification.
