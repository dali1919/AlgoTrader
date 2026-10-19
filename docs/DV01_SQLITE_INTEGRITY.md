# DV01 — SQLite corruption investigation and containment

> Qualification update (19 October 2026): [Lot 1/Lot 2 status](certification/README.md) records the later accepted fixed-basket price/return and Windows WAL reference-recovery campaign. Earlier local-run limitations and open recovery statements below describe their original execution. They do not negate that scoped certificate. The earlier corruption root cause remains unresolved; originals and global qualification limits are preserved.

Date: 2026-10-16. Baseline: PR #28, commit `c2891db835b15c84329cdddc3b43986ae0dc8d7c`, source tree `d659b07860916986cc7265f5b8a5f01c96abbbe2`.

## Decision

The startup integrity bypass is fixed. Three separate QA stores were reconstructed and validated. **The initiating cause of the original physical corruptions is not established; durable production ingestion is not certified.** Reconstructed files are QA outputs, not an authorized in-place production restoration.

## Confirmed findings

- Macro, News and Risk originals contain invalid B-tree page references, including references beyond the physical end of their files. This is physical SQLite corruption, not just rejected financial records or a foreign-key violation.
- Original files were preserved. Read-only preflight rejected all three; SHA-256 values were unchanged afterwards.
- Existing initialization could successfully migrate and initialize a store containing a corrupted, unrelated index. Three real SQLite regression tests reproduced this silent acceptance before the correction (3 failed, no exception).
- No production raw copy of an active specialist database was found in the inspected persistence paths. Legacy migration already uses SQLite's backup API.
- The working directory is synchronized in the background by ordinary file synchronization, including database files. This is a risk factor, **not causal proof**. A simple 150-transaction, 15,000-row writer passed both inside the workspace and under `/tmp`, with stable file identity and no integrity errors. The original failure was not reproduced by that monitor.
- The successful rebuilds used a non-synchronized active directory under `/tmp`. This isolates a variable; it does not demonstrate a different physical disk or prove that synchronization caused the failures.

## Correction

`SqliteSpecialistPersistenceProvider.InitializeAsync` checks **every existing specialist database**, then an existing legacy source, before any migration or initialization writes. Following the crash-recovery regression described in `DATA_QA_STORAGE_RECOVERY_COUNTS.md`, the verifier opens existing SQLite files in read-write (not create) mode with pooling disabled. SQLite can perform valid journal rollback before the complete `PRAGMA integrity_check` result is required to be exactly `ok`.

Corruption results and SQLite error codes `SQLITE_CORRUPT` / `SQLITE_NOTADB` produce a scoped `InvalidDataException` with preservation/rebuild guidance. Missing stores remain supported without creating files during preflight. Cancellation is honored. Native SQLite crash rollback is permitted; no application-level `REINDEX`, deletion, truncation, schema mutation, journal removal or speculative logical repair is attempted.

This is fail-closed **startup detection**, not a continuous corruption monitor, protection against an external file replacement, or proof of business-data completeness. Checking large existing stores adds startup I/O. A successful preflight is not a permanent lease on file health; external processes must not replace active files afterwards.

## Reconstruction results

| Store | Reconstruction input | Validated result |
| --- | --- | --- |
| Macro | Retained FRED/ALFRED response bodies | 10 series, 112,643 native vintage rows; replay inserts 0; strict observed-as-of 2020 returns 0 for all series |
| News | Retained official `20130401.export.CSV.zip` | 27,758 source rows = 25,427 native events + 2,331 rejected rows; complete cursor; replay inserts 0 |
| Risk | Original deterministic synthetic 500-asset scenario | 143,500 market bars; 25 requests of 20 assets; replay requests/inserts 0; repairs 1,000 historical projection rows without a provider call |
| Historical projection | Same synthetic scenario | 143,500 historical bars, matching Risk |

Macro series: CPIAUCNS, INDPRO, GDP, GDPC1, UNRATE, FEDFUNDS, DGS10, M2SL, VIXCLS, DEXUSEU. Earliest observation: 1913-01-01. The response cache does not retain request URLs. Response groups were associated with the preserved QA profiles using unique earliest observation dates and required exact post-normalization row counts. This association is documented in the rebuild manifest; it is **not independent authentication of series identities against FRED**. No API credentials were recovered or fabricated, and no new live source validation is claimed. Conservative observed-at timestamps were not backdated.

Risk data is synthetic capacity-test data, not real market history. No salvage of uncertain rows from corrupt stores was used as authoritative input.

All four final snapshots were made using the SQLite backup API and passed a full `integrity_check` and `foreign_key_check` after backup. The accompanying manifest records file sizes and SHA-256 values. Originals remain separate:

| Original | SHA-256 |
| --- | --- |
| Macro | `402d776ad58e9f9d8da1d5177b4691b717839717da6b7221cbe8cb75faed4344` |
| News | `42d894a2d1118589cfe6fcc9221d95d2720af63ee73c4279b4995b6f22f7389b` |
| Risk | `ccb3f80a70ae810a72ab9ac97d1d7e76ec3336427656ae990e0a31dbfb95ad00` |

## Verification

- Red: 3/3 corrupted-index startup tests fail against the baseline because initialization succeeds.
- Green: 8/8 integrity tests pass, covering the three scopes, malformed specialist/legacy headers, unchanged healthy bytes, absent files and cancellation.
- Final NUnit results: integration 508/508, unit 281/281, architecture 30/30, ingestion 22/22, document processing 5/5: **846 passed**.
- The isolated runner required copying `Fixtures/FedSeal.jpg` to its output directory, matching the project's existing `CopyToOutputDirectory` setting; the initial isolated unit run lacked that copied fixture and failed three tests. No product assertion was weakened.
- Production/test sources were compiled directly using .NET 8 Roslyn and retained dependency assemblies with warnings as errors. These are genuine NUnit executions, **not a successful standard solution build**.
- Standard `dotnet build` encountered a local CLI process-information failure. Standard `dotnet test --no-restore` failed with `NETSDK1004` because restored NuGet assets are absent in the reconstructed checkout. Coverage was not collected; the required 80% global and changed-source coverage gates remain unchanged and **uncertified locally**. Normal CI must run before merge.
- `git diff --check` passed.

## Operational containment and remaining qualification

1. Stop application writers before moving/restoring stores. Preserve the original database together with any `-journal`, `-wal` and `-shm` companions; never delete a hot journal to make an error disappear.
2. Use a dedicated durable local data volume outside ordinary file-sync roots for active SQLite stores. Do not use `/tmp` as production durable storage. Configure `Research:DatabasePath` and any `Persistence:<Domain>:DatabasePath` overrides consistently; do not silently switch an existing installation to an empty location.
3. Use SQLite backup or `VACUUM INTO` for live snapshots, then verify the snapshot. Do not file-copy or rsync an active database and treat the result as a consistent backup. Only promote a new validated store after explicit acceptance of its provenance and a controlled cutover with all writers stopped.
4. Repeat sustained/concurrent imports and process-interruption tests on the deployment volume while recording SQLite extended error codes, actual native library versions, journal modes, file identity and storage events. Correlate a recurrence with file replacement/truncation or filesystem I/O before assigning root cause.
5. Independently revalidate Macro series identities from authenticated source requests before considering that reconstruction production-qualified. Repeat normal build/test/coverage in CI. Do not close the physical-corruption incident solely because startup now fails safely.

Primary references: [SQLite corruption mechanisms](https://www.sqlite.org/howtocorrupt.html), [SQLite backup API](https://www.sqlite.org/backup.html), [limits of recovery](https://www.sqlite.org/recovery.html).
