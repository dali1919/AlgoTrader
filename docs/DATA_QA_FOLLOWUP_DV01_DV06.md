# Data QA follow-up: DV01–DV06

> Qualification update (19 October 2026): [Lot 1/Lot 2 status](certification/README.md) records the later accepted fixed-basket price/return and Windows WAL reference-recovery campaign. Earlier local-run limitations and open recovery statements below describe their original execution. They do not negate that scoped certificate. The earlier corruption root cause remains unresolved; originals and global qualification limits are preserved.

Source campaign: 16 October 2026, merged PR #27, baseline
`9f8d97965f79a860e155a6dacdabd9ab96d8b9c4`.

## Delivery and remaining release gates

| Finding | Delivery | Remaining qualification |
| --- | --- | --- |
| DV01: SQLite integrity incidents | Preserve both original failing databases, verify their SHA-256 before/after read-only audit, record actual managed/native SQLite versions and settings, repeat 500-asset and retained GDELT scenarios on fresh stores. | **Open release gate.** Neither incident's root cause is established. A successful repeat does not repair or certify either original database. Standard independent build and Windows/local-disk qualification are still required. |
| DV02: partial reference calendar discarded | Read intersecting immutable versions, apply the newest version per known date, reject known closed/uncompleted sessions in incoming and retained Risk/Historical data, report partial reference coverage explicitly. | Implemented and tested, including the retained real eight-ETF data. |
| DV03: verified history requested again | For partial calendars, avoid verified complete sessions when planning later imports, retain real missing-session repair, search the original older prefix on first import, and retain expiring negative-prefix caching. | Implemented and tested with deterministic provider-request assertions. Fresh eight-asset production-provider timing is not measured in this increment. |
| DV04: rejected legacy Common Crawl rows | Qualify all 11 retained real rows: six `parse-output/segment/...arc.gz`, five `crawl-002/...arc.gz`. Return explicit `UnsupportedLegacyArcFormat` diagnostics, keep raw evidence and support row-to-parent raw replay. | ARC extraction remains unsupported. Modern WARC validation and extraction are unchanged. Partial results do not claim historical completeness. |
| DV05: scanned Fed PDF OCR | Existing partial/OCR-required state is preserved. | Optional functional expansion from the QA report; no OCR engine is introduced or claimed. |
| DV06: older SEC submissions | Existing recent-submission behavior is preserved. | Optional functional expansion from the QA report; historical submission-file traversal is not implemented or certified. |

## Calendar contract

`ITradingCalendarStore.GetIntersectingAsync` returns snapshots in descending
creation time, then descending version ID for a stable tie break. The SQLite
reader validates every selected snapshot and its checksum. This is a read-query
extension using the existing window index; no schema/data migration is needed.
The pre-existing `GetCoveringAsync` contract remains available.

`TradingCalendarKnowledge` merges snapshots without treating gaps between them
as known days. A newer version overrides an older version only on days actually
covered by the newer snapshot. Quarantine reasons preserve the responsible
immutable calendar version. Historical quarantine remains retryable independently
of the Risk commit, and reconciliation runs after quarantine.

`HasReferenceCalendar` now indicates that reference knowledge intersects the
request. `ReferenceCalendarComplete` indicates that all requested calendar days
are independently described, after respecting the configured history start.
`CoverageBasis` reports `partial-reference-calendar` when appropriate. A ratio
of 1 over known sessions is not full-range completeness: `IsComplete` stays
false when calendar dates remain unverified. Unknown dates are neither declared
closed nor counted as verified missing sessions. Adjacent versions can jointly
cover a request, but a gap between versions cannot certify completeness.

The standalone calendar API and stored research snapshot selection still retain
their existing single-covering-snapshot contract; this increment changes market
synchronization and its coverage report. A union of market calendar versions does
not itself expand the research snapshot-selection policy.

## Replay and older-prefix policy

The partial-calendar planner distinguishes reference-backed completed sessions
from dates outside any reference window. It does not turn a first received price
into an inception date. On the first import, known missing sessions must not hide
an older unsearched prefix. Successful empty-prefix probes remain provider/catalog
scoped and expire after 24 hours. Internal missing sessions and unverified recent
tails remain fetchable. Existing fully covering-calendar planning behavior,
20-asset/3,650-day limits and cancellation boundaries are retained.

## Common Crawl legacy policy

The new index interpretation is versioned as
`commoncrawl-index-v2-legacy-diagnostics`. All 11 retained source descriptors are
in `tests/Integration/AlgoTrader.IntegrationTests/Fixtures/CommonCrawl/`.
The new unsupported-format outcome applies only to the qualified legacy path
shapes with valid URL, status, timestamp and byte-range metadata. It does not
relax WARC path validation or permit an ARC file to enter the WARC capture queue.

The diagnostic remains partial and includes the rejected/unsupported counts.
Raw lines, their containing index response and ingestion lineage remain durable.
Use the existing `POST /api/document-ingestion/replay` route with a rejected
`cc-index-row` item ID and a new replay key: it replays the complete parent index
capture without refetching. Until an ARC reader exists, replay correctly retains
the explicit unsupported outcome. Index/page continuation is unchanged.

## Red/green evidence

- Four original partial-calendar regressions failed before the fix (zero
  quarantined bars instead of one), then passed.
- The replay regression failed because requests overlapped verified complete
  sessions. It now asserts both no such requests and continued search of the
  unverified tail. It also verifies durable negative-prefix evidence.
- The retained 11-row ARC fixture initially returned only
  `QuarantinedIndexRows:11`; it now reports the explicit unsupported format,
  retains all rejected rows and completes a raw replay with no pending items.
- Added checks cover overlap at each end, both ends, no overlap on either side,
  store restart, immutable-version precedence, known missing sessions versus
  unknown dates, retained-projection quarantine and idempotence.
- Existing probe-expiry, internal-gap repair, modern Common Crawl and market
  acceptance tests remain enabled with their original assertions.

Final suites: **838 passed, zero failed** (500 integration, 281 unit,
30 architecture, 22 ingestion, 5 document processing).

See `validation/2026-10-16-followup/summary.json` for executed suite counts and
bounded scenario outcomes. The direct C# compilation used the .NET 8 compiler
with warnings as errors and the retained dependency assemblies. It compiled the
transitive integration dependency graph and all five tested suites from source.
This is **not** a successful standard NuGet-backed solution build or a newly
measured coverage report. Existing 80% global/changed-source CI gates remain
unchanged and have not been waived. No push is made while those checks are
unavailable.

## Storage qualification

The retained runtime reports `Microsoft.Data.Sqlite` 8.0.11 and native SQLite
3.41.2, with source ID recorded in the audit. Read-only diagnostic connections
reported journal mode `delete`, foreign keys enabled, and synchronous `2`.
The synchronous value describes these new diagnostic connections; it does not
prove the settings of the historical writers. The fresh stress databases also
used `delete`, and passed physical integrity and foreign-key checks.

Fresh 500-asset runs covered 1 January–14 October 2026: 25 provider requests of
20 assets, 143,500 rows in each projection, zero replay inserts/calls, and 1,000
Historical rows repaired without network access. Both `/tmp` and workspace runs
passed. Both paths report `overlayfs`; these are not two independent physical
storage backends, nor a Windows/NTFS reproduction.

The verified real GDELT archive from 1 April 2013 was replayed into a fresh store:
27,758 rows traversed, 25,427 native events, 2,331 rejected rows retained,
complete cursor, zero additional imports on replay, and physical/FK integrity
passed. Transport was controlled from the retained archive, not newly retrieved
from the live source. Original ZIP SHA-256:
`73AFA42C059BE917F457AF43C5C3EBBCF7EE985C2D71DC38F3671331F8BE24A1`.

The original two damaged databases still fail their checks. Their hashes and a
bounded diagnostic are recorded in the audit summary. They were not repaired,
reused for research, deleted or committed. No journal-mode change or speculative
persistence fix is justified by these results.

To close DV01: stop writers on the intended Windows/local disk deployment,
preserve the failed databases and sidecars, use an independent standard build,
record the actual native SQLite/source ID and writer settings, then repeat both
scenarios, cancellation/resume and restart with full integrity/FK checks. Record
storage type and directory synchronization/security software. A cause must be
reproduced and isolated before claiming a product or environment fix.
