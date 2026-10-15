# ADR 0011: Scoped documentary and macro collection persistence — A06 completion

## Problem

Data.Runtime still constructed SQLite adapters, parsed physical connection strings and executed SQL inside Fed/GDELT/Common Crawl/macro orchestration. Extracting one table at a time would break the atomic relationships among projections, immutable versions, raw-capture references and ingestion outcomes.

## Decision

Runtime collectors receive provider-independent ports. Physical connections, schemas and SQL transactions belong to Ingestion.Sqlite and persistence adapters; the composition root selects the actual owners.

| Contract | Responsibility | SQLite owner |
| --- | --- | --- |
| IDocumentCollectionStore | One scoped journal/provenance/projection/Fed port set; archive completion and Common Crawl capture commits; verified reads | SqliteDocumentCollectionStore |
| IArchiveDocumentProjectionStore | Joint document projection, native source/extraction version, provenance and ingestion output commit | ArchiveDocumentProjectionStore |
| IFedDocumentStore | Fed document/version/provenance commit; stored state/assets, metadata and error records | SqliteFedDocumentStore |
| IDataHubStore | Atomic macro native-version/vintage/current-projection batch; atomic GDELT candidate/title-snapshot batch | SqliteDataHubStore |
| IMacroVintageStore / INewsCandidateStore | Existing bounded macro/news read use cases | MacroVintageStore / NewsCandidateStore |

Document collection ports are registered by specialist key (Macro, News, Equity and Risk). The default document scope is News; the Fed collector receives Macro. Journal/provenance endpoint ports resolve from that same default collection scope, so collection, raw reads and replay share the selected owner. See ADR 0012 for keyed/unkeyed substitution and startup ownership. IDataHubStore owns the configured Macro and News connections. Runtime workers and manual collection endpoints no longer accept or inspect physical connection strings. Alternate ports may be registered through DI without altering collectors or controllers.

DocumentArchiveFetcher moves to provider-free general Infrastructure, receives IDocumentProvenanceStore and IDocumentIngestionStore, and retains HTTP/raw-capture behavior. It is also used by the SEC adapter, which explicitly supplies its own persistence ports. HistoricalDocumentIntegritySchema and macro/news readers move into ingestion adapters. Existing namespaces and HTTP shapes are retained; internal constructors now require ports and tests/bootstrap are updated explicitly.

## Transaction boundaries

- Archive completion commits the journal outcome and extraction attempt/capture result together. Invalid provenance rolls back the outcome; retained raw bytes remain available.
- A Common Crawl capture projection and its accepted row outcome commit together. A missing journal item rolls back the capture.
- A document projection, source/extraction versions, native GDELT event and ingestion output are committed by the existing projection adapter transaction.
- Fed projection/version/provenance writes retain their existing joint transaction. Stored assets and metadata retain their existing separate operations; this change does not claim an entire network backfill is one transaction.
- Macro native source versions, vintages and the latest projection remain one batch transaction. Invalid later rows roll back earlier rows.
- News candidates and title snapshots remain one batch transaction. Runtime retains upstream URL/date/size validation; malformed later candidate metadata cannot leave partial writes.

Raw capture acquisition and pending journal setup still occur before parsing, as before. Failed/canceled imports may retain raw captures and pending/rejected items for explicit replay. This preserves observability rather than pretending the entire HTTP operation is exactly-once or globally atomic.

Fed persistence receives the explicit extractor version from the collector, preventing independently hardcoded storage profile versions. Schema names, SQL shapes, extraction constants, hashes, temporal labels, configured database paths, idempotency keys and payload limits remain unchanged. No new package or migration is introduced.

## Verification

The new Data.Runtime architecture case first fails on its SQL-provider dependencies. All five targeted runtime/feature libraries (Data.Runtime, Research.Runtime, MarketData, Trading, Prediction) now prohibit direct driver/provider references and embedded SQL. General Infrastructure remains provider-free.

Real isolated database tests cover rollback of archive outcome on invalid attempt proof, Common Crawl capture insertion on missing journal item, the three macro representations on an invalid later observation, and candidate/title-snapshot rollback on malformed later news. Adapter substitution injects a real observed SQLite document scope through DI into the unchanged GDELT collector and verifies journal completion after restart. Existing feed/backfill, full text/PDF, raw replay, native-source, revision and source-identity acceptance tests remain active. Database IO is never mocked; HTTP/model services are stubbed.

Full Release/Debug builds, authenticated host/business startup and restart, production formatting, and unchanged global/changed-source 80% coverage gates are required. Source moves remain counted.

## Remaining findings

A06's runtime storage dependency extraction is complete for the audited workflows. Concrete adapter composition still exists by design; replacing ISpecialistPersistenceProvider alone does not replace every adapter. An alternate backend must implement the same transaction, provenance and temporal guarantees. A03 shared initialization, A04 migration/job ownership, A05 authorization, A07 bounded-memory IO and A08 recovery/observability remain separate work.
