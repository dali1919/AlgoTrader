# Current architecture and data model

Current implementation includes the selected persistence owners, revision-aware research, manual aggregation and market/recovery increments documented in the ADRs. The [14 October audit](ARCHITECTURE_AUDIT_2026-10-14.md) is a dated baseline; [certification status](certification/README.md) records the accepted Lot 1/Lot 2 scope and evidence.

## System shape

AlgoTrader is a modular .NET 8 financial research platform with independently executable business APIs. It has shared composition and local SQLite databases, rather than independent microservice data ownership. The compatibility Host remains available.

| Application | Owns HTTP operations | Worker | Development port |
| --- | --- | --- | --- |
| Data.Api | collection, source/version reads, documents, archives, Fed/macro, market bootstrap and calendars | DataHubWorker | 5190 |
| Analysis.Api | manual Macro/Equity/News/Risk analyses and module catalog | none | 5191 |
| Research.Api | discovery, historical/quant studies, backtests, datasets, prediction and event evidence validation | ResearchWorker | 5192 |
| Trading.Api | order intents, strategy evaluation/configuration and strategy state | OutboxDispatcher | 5193 |
| Host | compatibility surface containing all four endpoint libraries | all three | existing configuration |
| Benchmark.Api | direct provider checks through its separate Swagger pipeline | none | its launch configuration |

Business APIs select explicit MVC application parts and have no peer executable reference. All have shared operational/monitoring endpoints. Every business `/api` route requires `X-Admin-Token`; Benchmark uses a separate pipeline without this shared authentication middleware.

## Layers and project ownership

Visual Studio solution folders organize the projects; repository paths are unchanged. There are 43 production projects under `src`.

| Solution folder | Main contents |
| --- | --- |
| Domain | source identities, temporal contexts, integrity policies, documents and financial research records |
| Application | use cases/ports; pure Macro, Equity, News, Risk, Aggregation, Quant, Trading, Prediction and historical modules |
| Infrastructure | external adapters, document processing, MarketData, ingestion adapters and Data/Research runtime orchestration |
| Persistence Contracts | Common, Macro, Equity, News and Risk provider-independent contracts/scopes |
| Persistence Providers | domain SQLite adapters, shared document/snapshot implementation, historical/research/trading adapters and concrete provider composition |
| Presentation | four API executables, four endpoint libraries, Hosting/Hosting.Contracts, compatibility Host and Benchmark |
| Tests / Tools | unit/architecture/integration/shared test projects and explicit research tooling |

The folder classification expresses intended responsibilities, not a proof that every older module is storage-free. Trading/Prediction and runtime modules still contain concrete storage dependencies.

## Composition and flows

```mermaid
flowchart TB
  subgraph APIs
    D["Data API"]
    A["Analysis API"]
    R["Research API"]
    T["Trading API"]
  end
  D --> DR["Collection and archive runtime"]
  A --> AG["Specialist agents"]
  R --> RR["Research and backtest runtime"]
  T --> TR["Strategy and order use cases"]
  H["Shared hosting: DI, auth, initialization"] -.-> DR
  H -.-> AG
  H -.-> RR
  H -.-> TR
  AG --> P["Specialist ports and persistence scopes"]
  P --> S["Injected SQLite provider"]
  DR --> S
  RR --> X["Platform / legacy adapters"]
  TR --> X
  S --> B["Macro, Equity, News, Risk databases"]
  X --> L["Research and industrial databases"]
```

This is a responsibility overview. Selected storage ports and adapter composition are described in ADRs 0010–0017. Shared startup initializes the selected scopes; API route isolation does not establish data-access or failure isolation.

Typical verified analysis: an explicit temporal context identifies native versions and configuration; sources are checksum/availability verified; inputs are frozen; the specialist produces a typed result; immutable contracts/results are stored in its own scope. Cross-domain readers reject conflicting hashes. PR #21 implements manual verified aggregation with immutable specialist outputs, retained scoring policy and a distinct aggregation database (ADR 0009).

## Storage topology: intended domain owners versus actual wiring

| Store | Main roles | Current qualification |
| --- | --- | --- |
| macro.db | FRED/ALFRED native vintages; Fed documentary evidence; Macro contexts/results | Dedicated specialist scope |
| equity.db | SEC filing/fact versions, retained documents and Equity contexts/results | Official filing research; not complete worldwide coverage/valuation |
| news.db | GDELT/Common Crawl provenance, events/article references, documentary text, News contexts/results/cache | Metadata/events are distinct from full articles |
| risk.db | instrument/catalog/calendar versions, canonical market writes/revisions, native market reads, Risk features/results | Shared AdoMarketBarRepository now uses the configured Risk connection |
| aggregation.db | Manual verified aggregation, immutable specialist input lineage, scoring policy and results | Dedicated aggregation store; financial model quality remains separately unqualified |
| configured Research:DatabasePath | shared budget/reservations/quota/cache; historical projections and strategy settings/state | Not exclusively a budget database |
| algtrader-industrial.db | EF order/execution metadata, outbox, prediction/dataset/evidence/platform stores and retained legacy history | Market versions are transferred additively to Risk; new market writes belong to Risk |

The original four specialist files and the aggregation store do not replace all platform files. Concrete paths are configurable. Market writes and native Risk reads now share risk.db. Startup transfers missing legacy market versions/proofs without changing their recorded times or overwriting existing Risk projections. Projection-only legacy rows do not gain invented historical availability.

## Document model and full text

Document identity is separated from extraction versions and native source versions. The shared SQLite documentary implementation stores raw captures, attempts/ingestion states, extraction/manifests, current-version references and full content payloads.

Small/default representations can retain full inline text. Payload mode stores complete UTF-8 bytes in `document_content_payloads`, using gzip when smaller and identity otherwise, with stored/decoded sizes and hashes. Despite the option name `EnableExternalTextWrites`, this payload is external to the inline row, not external to the database. Readers expose descriptors, bounded materialization and full-text streams, with hash/length validation.

Default storage limits: 128 MiB stored, 512 MiB decoded, 64 MiB materialized. Larger or partial extractions must retain explicit status; no completeness guarantee exists for an arbitrary PDF merely because its metadata was ingested. GDELT daily events contain structured metadata; a full article requires a separately retained textual capture/extraction.

## Temporal and model boundaries

- Native contexts distinguish StrictObservedAsOf from HistoricalReconstruction. Version/hash/scope/availability/observed-time checks exist on verified specialist paths.
- Append-only market revisions coexist with a mutable current projection. Stored discovery now selects/fixes native revisions, defaults to StrictObservedAsOf for market inputs and requires explicit HistoricalReconstruction for later-ingested backfills. The snapshot's IDs/hashes/times/provider policy are persisted and hashed; other legacy input families retain their separate temporal limitations.
- Deterministic Macro/Equity and quantitative Risk agents are current implementations. News defaults to an offline lexical evidence model; paid/model implementations are substitutable and quota-controlled where registered.
- Manual verified aggregation is implemented with immutable specialist output lineage and a retained scoring policy (ADR 0009). No autonomous broker execution or proven alpha is delivered.
- Chronological folds, embargo and integrity checks improve research discipline but do not erase source-selection leakage.
- Lot 5 adds Domain-only portable research archives and dated purge/embargo selection without a schema migration or new dependency. The existing HTTP/model workflows retain their explicit integration boundaries; see [research-data controls and reproduction](certification/LOT5_RESEARCH_DATA.md).

## Verification and next work

The qualified combined source `d4e4d192` passed all 13 push/pull-request executions, 1,236 NUnit tests and 202 Python tests; global C# coverage was 91.8% and changed-source coverage 100%. Both main CI runs reissued the temporal/operational controls and final scoped research-data dossier. The original Windows recovery evidence remains limited to its retained market reference deployment, whose nonmarket stores start empty. See [current qualification evidence and exclusions](certification/README.md); these results do not qualify arbitrary deployments, real nonmarket completeness, multi-host HA or predictive/trading performance.

Market ownership and revision-aware discovery were corrected in PR #20; PR #21 implements aggregation. A06 now starts with injectable market/research/prediction/strategy ports (ADR 0010). ADR 0011 completes Data.Runtime transaction-oriented storage extraction. ADR 0012 makes document endpoint aliases and keyed archive/collection startup respect selected owners, defers database IO until startup, and moves legacy migration/EF bootstrap into SQLite adapters. ADR 0013 decouples order HTTP contracts and operational quota reporting from concrete adapters while preserving order/outbox transactions. ADR 0014 adds provider-independent federation/composition, SEC persistence contracts, coherent Trading backend selection and provider-free endpoint dependency graphs. Remaining work includes profile-specific initialization/migration ownership, operational access/recovery and bounded document IO. Provider selection remains explicit in composition rather than an automatic whole-platform switch. See [audit](ARCHITECTURE_AUDIT_2026-10-14.md), [Clean Architecture](CLEAN_ARCHITECTURE.md), [operations](OPERATIONS.md), [host/API structure](HOST_MVC_STRUCTURE.md) and ADRs [0006](adr/0006-specialist-persistence.md)/[0007](adr/0007-business-applications.md).
