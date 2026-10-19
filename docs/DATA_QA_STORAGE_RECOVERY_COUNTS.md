# Storage recovery and ingestion counters — QA corrections

> Qualification update (19 October 2026): [Lot 1/Lot 2 status](certification/README.md) records the later accepted fixed-basket price/return and Windows WAL reference-recovery campaign. Earlier local-run limitations and open recovery statements below describe their original execution. They do not negate that scoped certificate. The earlier corruption root cause remains unresolved; originals and global qualification limits are preserved.

Date: 2026-10-16.

## Scope and decisions

This increment combines the unintegrated PR29 integrity preflight with corrections for two subsequently confirmed defects. PR29 was merged into the former PR28 branch rather than master; the follow-up PR must target master and retain both the guard and these corrections.

### QA-DUR-01: valid rollback journal blocked startup

Read-only integrity preflight failed with `SQLITE_READONLY_ROLLBACK` (776) after a killed writer left a valid DELETE-mode hot journal. The database was recoverable through ordinary SQLite rollback, not logically corrupted.

Preflight now opens **existing files only** with `SqliteOpenMode.ReadWrite` and pooling disabled. SQLite may perform native crash rollback before `PRAGMA integrity_check` reads the database. No application schema/business writes run before all preflights pass. `ReadWriteCreate` is not used, so disappearance between the existence check and open does not silently create a replacement store. Full physical checks, cancellation and scoped rejection of genuine corruption remain in place.

Native journal rollback is not speculative logical repair. No journal is manually deleted, no corrupt page is rewritten by application repair code, and no in-place salvage is certified. Preserve suspect databases and their journals before operator-led investigations; preflight cannot prevent later external replacement or damage.

Three portable regression cases cover Macro, News and Risk. A separate test-only executable holds an uncommitted, cache-spilled SQLite transaction until the parent test kills that owned process. Restart must retain all 200 previously committed evidence rows unchanged and pass physical integrity without manual recovery. The executable adds no production service or external dependency beyond the existing SQLite package/version.

### QA29-01: `inserted` counted affected upserts

The HTTP response retains `inserted`, now with precise semantics, and adds `updated`, `unchanged` and `affected`. `MarketBarWriteResult` is an application-layer DTO and `UpsertWithResultAsync` is exposed through the persistence port. Outcomes are computed inside the same write transaction as immutable native revision capture and canonical persistence.

Each canonical operation first attempts insertion with conflict-do-nothing. Existing rows receive a conditional update only when stored OHLCV/provider fields actually differ. Exact replay does not update a canonical row. No outside-transaction pre-read is used to infer insertion counts under concurrency.

| Input outcome | inserted | updated | unchanged | affected |
| --- | ---: | ---: | ---: | ---: |
| New canonical key | 1 | 0 | 0 | 1 |
| Existing key, changed canonical values | 0 | 1 | 0 | 1 |
| Exact canonical replay | 0 | 0 | 1 | 0 |
| Empty input | 0 | 0 | 0 | 0 |

Counts describe **per-input canonical outcomes**, not distinct keys in a batch or the number of newly captured native versions. Duplicate identical inputs count as one insertion followed by unchanged inputs. New provenance can still produce a native observation even when canonical values do not change. `InsertMissingAsync` continues to preserve canonical provider priority while retaining source disagreement.

The existing integer `UpsertAsync` method remains available, now returning inserted plus value-changing updated canonical rows; exact replays return zero. Consumers needing the number of processed inputs should use their input count, not `affected`. Custom persistence implementations must implement the new result-bearing port method. JSON response field types and `inserted` spelling are preserved; clients must not depend on the old misleading value.

## TDD and local results

- Red: four new cases failed on the pre-correction candidate: three hot-journal startups failed with read-only error 8, and duplicate HTTP input reported 2 inserted rows instead of 1.
- Green: 12 focused integrity/HTTP cases passed after the correction. Existing corrupt-index/header rejection and unchanged healthy-file tests continue to pass.
- Added rollback regression: failure during canonical update rolls back an earlier insertion and every pending native revision in that batch.
- Added concurrent counting regression: four connections submitting identical duplicate batches produce a total of one insertion, zero updates, seven unchanged inputs and one immutable revision.
- Full local NUnit rerun: **852 passed** — 514 integration, 281 unit, 30 architecture, 22 ingestion and 5 document processing.
- All **11 durability acceptance scenarios** pass with no manual recovery: concurrent writers/readers, overlapping identical histories, live native backups, SIGKILL mid-transaction, SIGKILL after acknowledged commits, revision replay/reversion and explicit lock-timeout/retry, in DELETE and WAL modes where applicable.
- The formerly failing DELETE crash scenario now starts successfully, rolls back the entire uncommitted batch, and replays 100,000 canonical rows and 100,000 immutable revisions. Previously acknowledged 1,500-row batches survive separate hard-kill tests.
- Actual local Data application HTTP run: 100,000 initial rows return `{inserted:100000, updated:0, unchanged:0, affected:100000}`; identical replay returns `{inserted:0, updated:0, unchanged:100000, affected:0}`; a genuine correction returns `{inserted:0, updated:1, unchanged:0, affected:1}`. Canonical cardinality remains 100,000. Overflow and invalid-input rejection remain intact.
- Copies of the three original damaged stores remain rejected without changing either copies or original SHA-256 hashes. They are not counted as repaired.
- Direct .NET 8 compilation used warnings as errors. Standard local build/test remain blocked by the environment's CLI process-information failure/missing restored NuGet assets. Standard builds, analyzer checks and both unchanged coverage gates must be validated by GitHub CI before merge. No CI success is inferred from direct local compilation.

Bounded evidence summaries are under `docs/validation/2026-10-16-storage-corrections/`. Test-worker crash fixtures and generated stores are isolated; no production data cutover is performed.

## Remaining incident boundary

These fixes close the two reproducible application defects, not the initiating cause of the three earlier physical corruptions. Workspace file synchronization remains an unproven risk factor. Active production SQLite files must not be managed as ordinary live file-sync snapshots; qualification on the intended durable deployment volume, independent source authentication, Windows-specific fault testing and power-loss/disk-full testing remain separate gates. No blind WAL switch or dependency upgrade is claimed as a proven corruption fix.
