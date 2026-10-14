# Current architecture and data model

Reference: PR #20 code commit `8e2d37919f5ef17489b7a9656d25dd2c55a6ee83`, audited on 14 October 2026. This branch was not merged at audit time. See [the audit](ARCHITECTURE_AUDIT_2026-10-14.md) for confirmed limitations and acceptance criteria.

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

This is a responsibility overview. Some ingestion/research paths directly instantiate adapters. Shared startup registers and initializes all database scopes even in a specialized API; API route isolation does not establish data-access or failure isolation.

Typical verified analysis: an explicit temporal context identifies native versions and configuration; sources are checksum/availability verified; inputs are frozen; the specialist produces a typed result; immutable contracts/results are stored in its own scope. Cross-domain readers reject conflicting hashes. There is no completed Aggregation implementation (PR E).

## Storage topology: intended domain owners versus actual wiring

| Store | Main roles | Current qualification |
| --- | --- | --- |
| macro.db | FRED/ALFRED native vintages; Fed documentary evidence; Macro contexts/results | Dedicated specialist scope |
| equity.db | SEC filing/fact versions, retained documents and Equity contexts/results | Official filing research; not complete worldwide coverage/valuation |
| news.db | GDELT/Common Crawl provenance, events/article references, documentary text, News contexts/results/cache | Metadata/events are distinct from full articles |
| risk.db | instrument/catalog/calendar versions, native market read scope, Risk features/results; prediction/dataset/evidence stores currently wired here | Ongoing market repository writes are still wired to industrial.db: audit A01 |
| configured Research:DatabasePath | shared budget/reservations/quota/cache; historical projections and strategy settings/state | Not exclusively a budget database |
| algtrader-industrial.db | EF order/execution metadata, outbox and legacy market bars/revisions | Still an active platform store, not only a migration archive |

Four specialist files do not replace all platform files. Concrete paths are configurable. The global `AdoMarketBarRepository`/market synchronizer currently use the industrial connection while the native Risk reader uses risk.db. One-time legacy copying does not continuously mirror subsequent market writes.

## Document model and full text

Document identity is separated from extraction versions and native source versions. The shared SQLite documentary implementation stores raw captures, attempts/ingestion states, extraction/manifests, current-version references and full content payloads.

Small/default representations can retain full inline text. Payload mode stores complete UTF-8 bytes in `document_content_payloads`, using gzip when smaller and identity otherwise, with stored/decoded sizes and hashes. Despite the option name `EnableExternalTextWrites`, this payload is external to the inline row, not external to the database. Readers expose descriptors, bounded materialization and full-text streams, with hash/length validation.

Default storage limits: 128 MiB stored, 512 MiB decoded, 64 MiB materialized. Larger or partial extractions must retain explicit status; no completeness guarantee exists for an arbitrary PDF merely because its metadata was ingested. GDELT daily events contain structured metadata; a full article requires a separately retained textual capture/extraction.

## Temporal and model boundaries

- Native contexts distinguish StrictObservedAsOf from HistoricalReconstruction. Version/hash/scope/availability/observed-time checks exist on verified specialist paths.
- Append-only market revisions coexist with a mutable current projection. Stored discovery still reads the current MarketBars projection rather than selecting revisions known at the cutoff (audit A02).
- Deterministic Macro/Equity and quantitative Risk agents are current implementations. News defaults to an offline lexical evidence model; paid/model implementations are substitutable and quota-controlled where registered.
- Aggregation is a contract/module placeholder. No autonomous broker execution or proven alpha is delivered.
- Chronological folds, embargo and integrity checks improve research discipline but do not erase source-selection leakage.

## Verification and next work

The reviewed code has five passing GitHub workflows, Release/Debug builds, 563 discovered NUnit tests, additional architecture/smoke checks, and real startup/restart of all four APIs. Coverage is 89.1% global and 88.1% changed. These figures apply to the reviewed commit; no load/HA/restore certification is inferred.

Prioritize market ownership and revision-aware discovery, then profile-specific initialization/migration ownership, operational access/recovery and PR E. See [audit](ARCHITECTURE_AUDIT_2026-10-14.md), [Clean Architecture](CLEAN_ARCHITECTURE.md), [operations](OPERATIONS.md), [host/API structure](HOST_MVC_STRUCTURE.md) and ADRs [0006](adr/0006-specialist-persistence.md)/[0007](adr/0007-business-applications.md).

