# ADR 0010: Workflow storage ports — first A06 increment

## Problem and scope

Market synchronization and stored discovery depended directly on AdoMarketBarRepository. Research runtime embedded report/model SQL, and strategy/model controllers consumed concrete stores. A specialist provider replacement therefore did not replace these workflow adapters.

This first A06 increment covers market synchronization and queries, research archive and discovery reports, prediction models/training rows, and strategy configuration/position state. Data.Runtime feeder persistence is a separate remaining increment: Fed/Common Crawl/GDELT and macro collection couple source versions, raw captures, projections and journal completions inside transactions. Extracting those transactions requires cohesive commit ports rather than independently injectable table repositories.

## Decision

| Port | Contract owner | Default adapter owner |
| --- | --- | --- |
| IMarketBarRepository | Application | Persistence.Risk.Sqlite: AdoMarketBarRepository |
| IDiscoveryRunStore | Application | Persistence.Research.Sqlite: SqliteDiscoveryRunStore |
| IResearchArchive | Prediction (research document contracts) | Persistence.Research.Sqlite: ResearchArchive |
| IPredictionStore | Prediction | Persistence.Research.Sqlite: PredictionSqliteStore |
| IStrategyConfigurationStore | Trading | Persistence.Trading.Sqlite: StrategyConfigurationStore |
| IPositionStateStore | Trading | Persistence.Trading.Sqlite: PositionStateStore |

Market DTOs move into Application; archive DTOs move into Prediction. Existing namespaces, field names and adapter class names remain source compatible. DTO ownership follows their provider-independent use cases, not their historical namespace names. No new package or project is introduced.

MarketData, Research.Runtime, Trading and Prediction have no direct SQLite driver/provider-project dependency or embedded SQL. Controllers and orchestrators accept ports. The Hosting composition root binds defaults through TryAddSingleton, so a caller registering an alternate port before composition keeps that implementation. Startup initializes selected prediction/archive/strategy ports rather than directly constructing their analytical consumers' databases. Hosting still owns concrete bootstrap and shared initialization; A03 is not addressed by this extraction.

## Integrity and compatibility

SQLite schemas, configured database paths, JSON shapes, queries, normalization, source timestamps and journal semantics are preserved. The canonical market adapter remains backed by the configured Risk database. Stored discovery still freezes revision-sensitive inputs and keeps the same input hash/report payload.

Prediction training-row validation and prepared writes remain in one adapter transaction; a rejected row rolls back previous updates and new inserts in the batch. Strategy state keeps its chronological write condition. Report storage retains the prior table/insert/read behavior. Archive storage retains immutable snapshot identity, content verification and cross-domain read semantics.

The discovery constructor now requires IDiscoveryRunStore instead of a connection string. Internal consumers/tests explicitly pass the real adapter; external source consumers must make the same mechanical change. HTTP request/response contracts remain unchanged. A port does not guarantee global transaction coordination across independent stores.

## Acceptance

Architecture tests first fail against concrete references/SQL in MarketData, Research.Runtime and Trading; Prediction already satisfies the provider-free requirement. After extraction, all four boundaries are enforced. Existing real SQLite market/revision, stored-discovery, prediction rollback and stale-state tests remain active. New substitution tests inject an observed real SQLite prediction adapter through DI into the same controller, verify model persistence after restart and batch rollback, and check independently selected discovery report owners and cancellation. External network services may be stubbed; database IO is real.

Global and changed-source production line coverage retain their 80% blocking gates. Source moves remain included through git --no-renames. Full Release/Debug builds, console smoke checks, authenticated startup/restart and business-route isolation remain required.

## Remaining A06 work

Extract cohesive Data.Runtime ingestion write/query contracts, including atomic raw-capture/extraction/journal completion and macro vintage/projection writes. Remove provider knowledge from the remaining ingestion consumers only after their real transaction acceptance tests pass. This increment does not introduce placeholder non-SQLite providers, rename physical databases, coordinate migrations, or claim the whole platform is provider-independent.
