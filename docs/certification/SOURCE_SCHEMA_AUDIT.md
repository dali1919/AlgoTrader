# Lot 1 source, schema and test audit

## Audited baseline and limits

Production baseline: `404b79c37d588e0f3a23825a51cdb5bed71e968b`. Pre-closure PR head: `239560082566c98702422f2e5256cfd0b48bacab`. The local snapshot contains **43 production projects and 608 production C# files**. Every imported production C#/project blob matches the original pinned Git blob; this increment changes no production C# behavior. The complete project-reference graph, SHA256 file inventory and **26 explicit migration call sites** are retained in `evidence/closure/source-inventory.json`.

Audit work combines source/DDL inspection, targeted real-database execution, retained method-level NUnit evidence, and the separately identified full CI run. A source file or passing project alone is not used as proof that an independently specified financial oracle is satisfied. The requirement JSON records the specific source entry points and named tests for each requirement. The 124 specifications are the first explicit elaboration of the previous generic campaign inventory; IDs, ranges and priorities are preserved.

## Actual fresh startup schemas

The new `SchemaCertificationTests` initializes the production specialist provider twice in a unique temporary directory. It inspects `sqlite_master`, the migration ledger, `PRAGMA integrity_check` and `PRAGMA foreign_key_check`. The JSON excludes nondeterministic ledger application timestamps; the second initialization must reproduce the same DDL and component/version/checksum tuples.

| Specialist | Tables | Triggers | Explicit indexes | Applied migrations | Integrity | FK violations |
| --- | ---: | ---: | ---: | ---: | --- | ---: |
| Equity | 9 | 16 | 1 | 3 | ok | 0 |
| Macro | 8 | 13 | 1 | 3 | ok | 0 |
| News | 13 | 23 | 1 | 4 | ok | 0 |
| Risk | 24 | 19 | 8 | 9 | ok | 0 |

Counts exclude SQLite-internal objects. These are **startup schemas**, not a claim that every lazy document/dataset schema is initialized by application startup. The raw DDL and exact applied migration checksums are in `evidence/closure/schema-baseline.json`. Lazy modules are covered separately by source migration inspection and executed persistence tests.

The Risk startup store includes tables generated from the shared trading DbContext. Four distinct specialist files therefore do not mean every table in each startup schema is exclusively owned by that business domain. Narrowing that schema footprint would be a separate migration/refactoring task, not a change made during this audit.

## Campaign source inspection and findings

| Campaign | Reviewed implementation | Established behavior and residual qualification |
| --- | --- | --- |
| A — instruments | `InstrumentCatalog`, `InstrumentCatalogFactory`, `InstrumentCatalogSql`, `SqliteInstrumentCatalogStore` | Stable IDs, dated mappings, proxy rationale, relation FKs and overlap guards exist. The catalog root has payload/hash identity. Synthetic persistence/import cases pass; independent delisting and constituent-history truth remains unqualified. Child projections must not be assumed fully immutable merely because the root has an update trigger. |
| B — prices | `MarketBarInput`, `AdoMarketBarRepository`, `MarketAdjustedCloseSchema`, `StoredMarketRevisionSelector` | Raw and optional adjusted quotes are separate. Paired convention/value constraints and non-finite checks exist. Synthetic correction/replay cases preserve raw close. No independent split/dividend factor-vintage oracle is attached. Provider priority does not numerically reconcile financial disagreements. |
| C — calendars | `TradingCalendarIntegrity`, `TradingCalendarSql`, `SqliteTradingCalendarStore`, `MarketCoverageEvaluator`, synchronizer | Versioned calendars, closures, half-days and partial-window handling exist and pass fixture acceptance. Peer agreement is not accepted as an independent calendar. Dated exchange/DST source qualification is still required. |
| D — macro | `FredAlfredMacroDataProvider`, `SqliteMacroSourceStore`, `MacroSourceSql`, `DeterministicMacroAgent` | Native versions preserve publication and observed ticks. Strict reads require both. Pagination/retry fixtures pass. The deterministic agent checks supported monthly profiles and rejects ambiguous values at the latest release rather than inventing a revision order. Real intraday release timing and economic-reference qualification remain open. |
| E — documents | provenance/ingestion SQL, `SqliteDocumentProvenanceStore`, `ResearchArchive`, verified content reader | Raw blobs, captures, extraction attempts, outcomes and immutable versions exist; the audit does not call them absent. Executed cases check byte deduplication, distinct fetches, failed extraction, legacy provenance and immutable metadata. Pinned raw-to-extractor replay and independent multilingual/annex quality require wider qualification. |
| F — temporal integrity | market selector, native macro reader, research archive, `TrainingDatasetIntegrity` | Exact availability/capture boundaries and corrected source snapshots pass the linked offline cases. One end-to-end market+macro+document strict workflow is not established by isolated source tests. Equal-time conflicting market observations need an explicit rejection/tie oracle before assuming permutation invariance in that case. |
| G — providers | TwelveData, Alpaca, FRED/ALFRED adapters and market synchronizer | Request clipping, exclusive-end adaptation, pagination, cancellation and bounded retry have executable fixture evidence. Live-source availability, entitlements and independent convention/price reconciliation are not inferred from those fixtures. |
| H — persistence | specialist provider/options, integrity preflight, migration helper, revision journal | Distinct paths, transactions, checksum validation, FK constraints and migration ledgers exist. Additional tests verify atomic catalog/revision writes and concurrent replay. Hot-journal/physical-corruption tests exist and passed in the full CI project; those methods remain NotRun in the retained requirement-specific local campaign. Operational backup/RPO/RTO and corruption root-cause evidence remain open. |
| I — replay | market journal/repository, ingestion journal, synchronizer | Exact replay, correction/reversion, conflicting batches, cancellation, dated imports and avoiding redundant verified-day fetches have scoped direct evidence. This is not a general exactly-once claim for every external ingestion protocol. |
| J — APIs | market/document ingestion controllers and authorization helper | Named HTTP regression candidates are mapped. Complete-project CI is green; the matrix retains NotRun for cases without a bound local per-method execution file. Helper token tests do not alone certify middleware/routing protection. Scoped purge/retention consequences need explicit acceptance. |
| K — workload limits | repository/source read caps, synchronization windows | Implementation limits and batching exist. No production-like benchmark was executed. BR-LOCAL-01 is a declared provisional engineering profile (4 vCPU, 8 GiB, local SSD), not measured performance or a contractual SLA. Its budgets are explicit specifications for subsequent measurement. |
| L — reproducibility | `SqliteSnapshotPersistence`, `SqliteTrainingDatasetStore`, dataset integrity, research orchestrator | Verified input manifests and immutable datasets already exist. Executed cases cover frozen native version resolution, catalog canonicalization and separate feature/label horizons. Portable export/import of a complete cross-source corpus into a clean environment remains a distinct requirement. |
| M — operations | authorization helper, specialist paths/provider, operational controllers | Exact token comparison and startup store separation have direct offline evidence. Secret redaction, network fetch trust boundaries, retention and operator restore procedures require dedicated acceptance rather than source-name assertions. |
| N — quant use | dataset integrity, training persistence, research orchestration | Features and outcome labels have separate definitions/timestamps. Independent historical crisis/event fixtures, fold purge/embargo and executable-return assumptions remain unqualified. This audit develops no prediction model and reports no strategy profitability. |

## Constraint and migration assessment

The migration ledger keys `(component, version)`, stores a SQL checksum and rejects a changed script for an already applied version. Executed migration tests cover exact replay, checksum mismatch and a failed script rolling back schema plus ledger. There is no inferred universal migration framework guarantee beyond those cases.

Instrument relations use FKs and effective-window overlap guards. Macro sources have content identity/checksum and update/delete protection. Market revisions retain provider, bar/adjustment profile, payload and captured ticks; canonical prices remain a projection. Adjusted quote fields use paired constraints and preserve legacy null semantics. Document provenance and ingestion modules have immutable journal triggers and retained raw hashes; extraction/completeness seals and training/input manifests are present in the inspected lazy migration sources.

Checksums detect inconsistent bytes against a retained hash. They do not establish that an external price, publication date or document text is financially correct, nor do they replace independently held provenance.

## Result interpretation

The canonical assessment has **70 VerifiedOffline, 8 Partial, 12 NotRun and 34 Gap** requirements. Every non-verified requirement has a linked gap, role owner, follow-up lot, next action and explicit closure criterion. `NotRun` means no bound requirement-specific retained execution, not that the entire repository test project was never run. `Gap` means missing qualifying evidence, not necessarily missing code.

Lot 1 can close as a specification/audit/evidence baseline with these findings. Data Backtest-Ready release remains withheld: **32 P0 qualification follow-ups** are open. See `LOT1_TRACEABILITY.csv`, `LOT1_GAPS.json` and `LOT1_CLOSURE.md`.
