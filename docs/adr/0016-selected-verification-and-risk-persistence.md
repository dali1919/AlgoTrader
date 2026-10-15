# ADR 0016: Selected verification and Risk persistence

## Problem

PR #22 review reproduced readable SEC reports whose snapshots were rejected after collection substitution, Market/Risk writes and catalog state diverging after specialist-provider substitution, and exact documentary reads whose availability depended on reader order.

## Decisions

- IAnalysisInputVerifier is a provider-independent Application contract; its namespace is retained. Collections and SEC persistence expose their owner-local verifier. The existing SQL proof implementation moves intact into Ingestion.Sqlite, retaining raw captures, extraction seals, hashes, scope, temporal policy and native source checks.
- SelectedAnalysisInputVerifier groups native references by their selected family verifier and documentary references by their selected collection owner. Document lookup checks immutable identity conflicts before owner-local proof validation. Missing sources and invalid proofs fail before snapshot persistence. Each owner retains its own verification transaction and source-family proof cache; no global transaction across source owners is claimed.
- SpecialistSnapshotRouter requests a selected IInputSnapshotStoreFactory with this verifier. The backend invokes verification within its existing freeze operation, preserves atomic workflow/manifest writes and immutable request keys, and returns existing snapshots without requiring live source revalidation. News, Equity, Macro and Risk facades use the same routed snapshot port in host composition. Standalone SQLite stores retain their local verifier by default. Alternate specialist backends supply both native verifiers and a snapshot factory targeting their initialized snapshot storage.
- The selected Risk provider supplies IMarketBarRepository, IInstrumentCatalogStore and ITradingCalendarStore alongside revision/exact observation readers. Root startup saves the catalog into this selected owner. Default SQLite construction retains configured logging. Individual explicit port overrides remain supported and must preserve their intended source/catalog owner; overriding one port is not a global backend switch.
- Federated exact documentary reads compare all AnalysisDocumentSource identity fields, including AvailableAtUtc. Both the composed reader and standalone provider fallback reject contradictory copies; identical copies remain valid. The snapshot verifier applies the same conflict policy.

## Verification

Red tests reproduced selected SEC freeze failure, a selected Macro document invisible to snapshot verification, the fallback Risk catalog, and conflicting documentary availability accepted in both reader orders and the provider fallback. Green tests use real isolated SQLite storage and cover selected SEC import/read/freeze/restart with inline/external content, selected documentary proofs, bad hashes, future references, missing seals, cancellation, immutable replay, atomic workflow/snapshot rollback and retry, selected Market/catalog/calendar/exact reads/freeze/restart without a fallback Risk file, and identical/conflicting duplicate documents.

Release/Debug builds with warnings as errors, full NUnit suites, host/business API startup/restart, formatting and unchanged global/changed-source 80% coverage gates remain required. No package, schema, database path or HTTP contract changes. Multi-process coordination, shared per-profile startup, measured memory limits and coordinated recovery remain separate operational work.
