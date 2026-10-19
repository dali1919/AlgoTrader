# Initial-load qualification: BA01–BA11 and Q01–Q03

> Qualification update (19 October 2026): [Lot 1/Lot 2 status](certification/README.md) records the later accepted fixed-basket price/return and Windows WAL reference-recovery campaign. Earlier local-run limitations and open recovery statements below describe their original execution. They do not negate that scoped certificate. The earlier corruption root cause remains unresolved; originals and global qualification limits are preserved.

Validated on 2026-10-15 from merged PR #25, commit `e9b48e48c390148466242c5628720888691fb223`. The baseline passed 429 integration, 281 unit, 30 architecture and 22 ingestion tests. The corrective increment passes the full 446-test integration suite plus the added EWJ holiday regression, covering 18 new scenarios in total. Machine-readable results and source fingerprints are in [qualification evidence](evidence/initial-load-qualification-2026-10-15.json).

## BA acceptance matrix

“Automated” means real isolated SQLite databases with controlled external HTTP. “Retained-source” means the original captured source bytes were replayed. “Live” means new requests were made to the official upstream service. These are different levels of evidence.

| Ticket | Acceptance boundary | Verification and result |
| --- | --- | --- |
| BA01 | Separate requested/effective scope, retrieval, usability and coverage; explain partial/failed/confirmed-empty outcomes | Market coverage tests, Common Crawl lookup tests and new Fed outcome tests pass. Fed RSS/backfill responses now expose the same distinctions plus coverage basis/reasons. An index traversal cannot certify an independent exhaustive Fed inventory. A feed item budget produces partial retrieval with explicit deferred item count. |
| BA02 | Independent calendar, closed-session quarantine and missing-session detection | `MarketCoverageEvaluatorTests` and `MarketAcceptanceTests` pass. Incoming and preexisting off-calendar bars are quarantined in both projections. The exact retained EWJ 2025-12-25 values were replayed against an explicit reference closure: both active projections are cleaned, two immutable revisions remain, and a repeat creates no additional quarantine. Closed reference windows need no provider request. This run does not certify a newly supplied production exchange calendar. |
| BA03 | Bounded long-history windows, durable progress and explicit unavailable periods | `MarketAcceptanceTests` passes for 6,001 days, later-window failure and restart. Earlier committed windows survive. Uncertified/missing history cannot become complete solely from peer observations. |
| BA04 | Repair Risk/Historical projections without duplicates after interruption | Real SQLite trigger failure between commits, deleted Risk session and missing Historical projection tests pass. Historical repair from retained Risk OHLCV requires no network. |
| BA05 | Exhaust the original 169,538 GDELT rows with restart-safe row outcomes | Retained official ZIP SHA-256 verified; 170 batches of at most 1,000 rows imported 169,538 native events, zero rejections, one source-byte load, terminal cursor 169,538. A repeated complete request imported zero. Final SQLite integrity check returned `ok`. See the first-attempt limitation below. |
| BA06 | Distinguish confirmed empty indexes from HTTP failures; retain diagnostics and bounded retries | `CommonCrawlLookupAcceptanceTests` passes for 404/504, incomplete evidence, retries, invalid metadata and persistence rejection. Live probes observed complete zero-page results and 502/503. Those failures are not evidence of historical absence. |
| BA07 | Advance distinct WARC captures across batches, workers and restarts | `ArchiveProgressAcceptanceTests` and `CommonCrawlWorkflowIntegrationTests` pass for queue progression, expired leases, retry budgets and migrated completed work. A successful extraction is not downloaded again. |
| BA08 | Historical collection selection and explicit pagination | Multi-page historical collection, multi-year overlap, offset and unknown-scope tests pass. Continuation is bounded to explicit collection/page selection. |
| BA09 | Review decorative PDF images, preserve unresolved OCR and replay six original PDFs | Six retained FOMC PDFs replayed again: 98/98 pages, no failed pages, no truncation, zero pending OCR pages; hashes match the PR #25 replay. Unknown images remain unresolved in unit tests. |
| BA10 | Discover Fed documents and immutable versions through scoped APIs | `DocumentCatalogAcceptanceTests` and `FedDocumentDiscoveryAcceptanceTests` pass: selected Macro store, date/source/quality filters, point-in-time latest selection, scope collisions, full text/manifests and cursor continuation. |
| BA11 | Invalid GDELT requests return 400; extraction limit semantics are explicit | `CommonCrawlWorkflowIntegrationTests`, `FullWarcTextTests` and the new article-chain test pass. A 1,000-character compatibility parameter does not truncate a 110,000+ character archived article. Persisted text remains full text. |

## Q01: revisions and historical availability

`MacroRevisionRecoveryAcceptanceTests` exercises a second ALFRED response containing a new revision. Both native values remain accessible. A cutoff between local collections sees only the first value in `StrictObservedAsOf`; earlier economic-release cutoffs require the explicitly named `HistoricalReconstruction` mode. `Source=ALFRED-vintage` remains attached to the native evidence.

Two red checks found real projection defects: replaying an older release overwrote `external_macro_observations`, and a corrected value at the same vintage timestamp left `macro_vintages` inconsistent with the current/native projections. The SQLite adapter now updates changed vintage values while retaining both immutable native observations, and derives the current projection from the newest retained release rather than request iteration order. Unchanged replay remains idempotent.

`SecRevisionRecoveryAcceptanceTests` imports original/amended annual 10-K, 20-F and 40-F reports. Original text, facts and exact version IDs remain accessible; a pre-amendment local cutoff excludes the amendment. IFRS facts are exercised for the 20-F fixture. Amendments have separate official accession IDs, not in-place replacement of the original filing.

`FedRevisionCoverageAcceptanceTests` imports historical 1936, 2008 and 2025 fixture indexes, then changes the document body at the same URL. Both texts survive, the old cutoff resolves the original version, unchanged replay adds no version and the correction becomes available only at its new observation time.

## Q02: interruption, rejection and repair

A real SQLite trigger interrupts macro projection insertion after the native append stage. The enclosing transaction rolls back native versions and both projections. A new store instance then imports the batch twice without duplicates.

SEC trigger tests stop either extraction-version insertion or corporate-report insertion. The first red run exposed an unclosed source item that prevented finishing the run; the second exposed an unjournaled report-projection failure. Source write failures are now rejected with a durable reason. The report projection has its own captured journal item, completed only after persistence. Failed report projections are quarantined without reclassifying already accepted text. Restart recovers the missing report and reuses the identical text version. The repeated successful import leaves one report and one extraction version.

Actual cancellation still preserves the original interrupted journal as audit evidence; this change does not erase or falsely finish abandoned work. Existing GDELT raw-replay, lease, quarantined-row and two-database market recovery tests also pass.

## Q03: extended sources and archived text chain

Fresh official SEC requests imported three Apple 10-Qs and one **10-K** (427 extracted facts), plus one TSMC **20-F** (two extracted facts). All returned complete extraction classification, no import errors, zero pending journal items and identical report IDs on repeated import. A complete extraction classification does not certify an exhaustive fundamental-data inventory. No new remote amendment occurred during this run; amendment transitions are covered by the controlled HTTP tests above.

Fresh retrieval of the official [January 2020 FOMC minutes](https://www.federalreserve.gov/monetarypolicy/fomcminutes20200129.htm) returned HTTP 200, complete raw capture and HTML manifest, 88,059 extracted characters and no extraction gaps. The probed `fomchistorical2025.htm` URL returned 404; that single URL does not establish absence of Fed documents for 2025.

`ArchivedArticleChainAcceptanceTests` executes the entire GDELT ZIP → immutable event → Common Crawl index → validated byte-range WARC → sealed full-text extraction → event/article resolution chain. Before extraction the article is unavailable. Afterwards it is complete, includes its final paragraph beyond 110,000 characters, preserves historical archive time, and remains absent from an earlier strict local cutoff. Repeating extraction issues no second WARC request. No request to the live article URL is made.

Live lookup attempts on four URLs from the retained GDELT archive and selected 2020 Common Crawl indexes returned zero-page results or 502/503. **A successful fresh live GDELT-to-WARC article chain is not established by this run.** The complete automated chain is validated; broader upstream archive availability remains a separate coverage limitation.

## Operational contract and remaining limits

Fed reports expose `requestedScope`, `effectiveScope`, `retrievalStatus`, `usabilityStatus`, `coverageStatus`, `coverageBasis` and `coverageReasons`. Requested RSS feed URLs and the item limit remain retained in the journal settings identified by `runId`. RSS `deferredItems` reports feed entries excluded by the configured item budget; raising that budget within its supported bounds or using historical backfill is required to widen the scope. Repeating the same bounded RSS prefix is not a historical cursor.

Fed archive discovery reports `ArchiveIndexBudgetReached` if unvisited indexes remain after the safety bound. Successful discovery still has `coverageStatus=partial` with `NoIndependentFedInventory`; a retrieval result of `empty` describes the queried feed/index discovery only. `usabilityStatus` describes the classifications processed in that run, including unchanged documents. The catalog remains the durable cross-run quality inventory.

The first GDELT replay in the workspace stopped around 51,000 rows with SQLite error 11 and a malformed database. That database was preserved. A separate temporary database completed all 169,538 rows with final `integrity_check=ok`; the initial corruption cause remains undetermined. No claim is made that application code repaired a corrupt database.

Local Roslyn compilation with warnings as errors and the NUnit checks passed. The standard local `dotnet build` command exited 1 with `Build FAILED` and no emitted warning/error details; standard Release/Debug builds, startup/restart, formatting and both unchanged 80% coverage gates must be confirmed by the PR CI. This qualification does not validate profitability, production entitlements or universal provider coverage.

The repeatable automated suite is `dotnet test tests/Integration/AlgoTrader.IntegrationTests/AlgoTrader.IntegrationTests.csproj`. The new cases reside in `MacroRevisionRecoveryAcceptanceTests`, `SecRevisionRecoveryAcceptanceTests`, `FedRevisionCoverageAcceptanceTests` and `ArchivedArticleChainAcceptanceTests`.
