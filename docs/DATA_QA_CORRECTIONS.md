# Data QA corrections: QA01–QA09

> Qualification update (19 October 2026): [Lot 1/Lot 2 status](certification/README.md) records the later accepted fixed-basket price/return and Windows WAL reference-recovery campaign. Earlier local-run limitations and open recovery statements below describe their original execution. They do not negate that scoped certificate. The earlier corruption root cause remains unresolved; originals and global qualification limits are preserved.

This increment follows the extreme-history Data validation on merged PR #26
(`a195005dc296c9aa1248dddffb6ed740193ce50e`). It changes ingestion and API
contracts; it does not certify universal historical coverage or profitability.

## Acceptance mapping

| Ticket | Behavior | Automated verification |
| --- | --- | --- |
| QA01 | TwelveData requests the following date as its exclusive end; Alpaca uses explicit UTC bounds through the following midnight. Both adapters clip responses to the original inclusive session dates. Existing missing sessions remain eligible for repair by bootstrap. | Provider regressions for 1999-12-29, 2019-12-24 and a DST boundary; Alpaca intraday/extraneous-session check; existing long-window/reconciliation tests. |
| QA02 | On an explicit FRED vintage-limit error, discover actual vintage dates, paginate that inventory and request bounded batches with output type 1 and explicit vintage dates. Preserve original real-time period starts and merge repeated intervals without inventing release dates. | A 2,001-vintage response exceeds the original ceiling and is imported in bounded batches with distinct availability dates. Existing point-in-time/revision/recovery tests remain applicable. |
| QA03 | Advance observations by raw row count, including missing values. Validate stable totals, exact offsets, page sizes and progress. Conflicting values for one observation/vintage fail closed. | Multi-page response containing a missing value; empty intermediate page, repeated offset and changing count all fail instead of returning a partial success. |
| QA04 | Risk rejects timestamps beyond the current UTC clock plus five minutes, before any write in the batch. Forecasts must not enter the observed-price repository. | Mixed valid/future batch leaves the real selected SQLite store empty; the HTTP route returns a client error. |
| QA05 | Synchronizer splits each source request into at most 20 assets and at most 3,650 calendar days. Provider quotas and existing bounded persistence still apply. | Universes of 21, 28 and 500 synthetic assets pass with an external provider enforcing 20, exact projection counts and an idempotent replay. |
| QA06 | Expected argument errors return 400; oversized HTTP batches return 413; concurrent market synchronization/cleanup returns 409 using a dedicated exception. Unexpected failures retain 500. | Actual HTTP validation, recovery after rejected input, concurrent bootstrap and updated existing host contract tests. |
| QA07 | Data/Composite readiness additionally probes the selected Risk, Macro, News and Equity readers through their injected ports. Per-store failures produce unhealthy readiness. | Temporarily rename a required table in each selected database: readiness becomes 503 and returns 200 after restoration. |
| QA08 | Market read date-only boundaries mean UTC midnight. Intraday values require an explicit offset. This endpoint's timestamp interval remains inclusive. | Same result for date-only and explicit UTC boundaries across DST; an intraday timestamp without offset returns 400. |
| QA09 | Persist successful empty-prefix searches in the Risk store with a 24-hour retry deadline. Scope by provider, asset, instrument/mapping or immutable catalog identity. Skip only searched prefixes; recover internal gaps and new sessions; retry after expiry. Clear history also clears probes. | Real SQLite restart with/without a catalog, an internal missing session, a new session, expiry and clear; successful empty history differs from transport failure, invalid data or cancellation. |

## Historical search policy

`market_history_probes` is an additive, versioned Risk migration behind
`IMarketHistoryProbeStore`; the synchronizer has no SQLite dependency. A probe
means **searched without usable bars**, not instrument inception, entitlement,
or proof that no source data exists. The existing coverage evaluator remains
in charge; deferred prefixes do not turn a partial result into complete.
Coverage warnings expose the retry deadline. Unsuccessful transport/persistence
operations and cancellation do not create a successful probe. Internal gaps at
or after the first stored session are never recorded as empty prefixes.
An adapter may additionally declare a request-policy floor. The synchronizer
loads the supported range while preserving the original requested scope and
an explicit warning; it never treats that floor as an instrument's inception.

Probe keys include immutable catalog identity when a catalog is selected, so
resolved historical ticker variants and configured assets use the same scoped
search history. Changing the catalog invalidates reuse. The fallback key
includes instrument and effective mappings. Rechecking occurs after 24 hours;
this is intentionally a temporary negative cache, not permanent exclusion.
The calendar reference and source availability assertions remain independent.

## FRED protocol

The normal all-period request remains available for smaller series. Only the
specific vintage-limit failure selects the inventory/batch path. JSON batches
use 250 vintage dates to bound query length below common proxy limits, below
the upstream 2,000-vintage ceiling. Requests are sequential and cancellable. Transport failures, timeouts, 429 and
5xx receive at most two retries. Retry-After is respected up to one minute;
a longer cooling-off period fails explicitly without retrying early.
Both inventory and observation pages validate pagination independently.

Live FRED output can clip an unchanged real-time period to the first requested
vintage of a batch. Combining batches therefore retains consecutive value
changes for each observation date, rather than publishing repeated baseline
values as new releases. A genuine revision, including a return to an earlier
value, remains a distinct vintage. A regression exercises this exact boundary.
Availability remains conservative. A reported vintage can predate its own
observation date in real VIX holiday carry-forwards. Effective usage is held
until at least the observation date at 23:59 UTC; this derived eligibility is
not represented as an exact publication timestamp. Local observation timestamps
are never backdated. A retained VIX regression verifies historical and strict
cutoffs without weakening the native store's chronology guard. Provider or page failure aborts the
fetch rather than persisting a falsely complete partial set; replay uses the
existing idempotent transactional Macro persistence.

Protocol references: [observations](https://fred.stlouisfed.org/docs/api/fred/series_observations.html)
and [vintage dates](https://fred.stlouisfed.org/docs/api/fred/series_vintagedates.html).

## Verification and deployment

Meaningful red checks were executed before production changes:

- Provider regressions: 9 failures covering inclusive endpoints, FRED pagination
  and vintage limits; the corresponding green run passes all 9.
- HTTP/data regressions: 4 failures covering future prices, errors, dates and
  readiness; the corresponding green run passes all 4.
- Planning regressions: the empty-prefix restart and universes 21/28/500 failed
  before request planning and batching were implemented; all pass afterwards.

Subsequent tests extend readiness to all four stores, verify concurrency and
exercise catalog-backed search evidence, expiry and failure classification.
The latest complete local integration run passed **483/483**, alongside
**281/281 unit**, **30/30 architecture**, **22/22 ingestion** and **5/5 document-processing** tests. Verification used local
Roslyn compilation with warnings treated as errors and the retained NUnit
runner. Production whitespace verification passes.

The standard solution build was attempted and failed with NETSDK1064 because
local NuGet packages are missing (47 errors). CI must confirm standard builds,
test discovery, startup/restart and both unchanged blocking **80% global and
80% changed-source** coverage gates. No gate or production-source denominator
is weakened by this increment.

Fresh TwelveData probes recovered all 12 previously missing asset/session pairs:
four on 1999-12-29 and eight on 2019-12-24. Each was persisted in both isolated
projections; repeating persistence inserted zero.

Official FRED pages were collected during this campaign, using a diagnostic
Python transport because direct local .NET HTTP calls timed out. Replaying the
retained complete pages through the final C# adapter and a fresh SQLite store
imports 16,185 numeric DGS10 vintages (1962-01-02 onward) and 9,314 VIXCLS
vintages (1990-01-02 onward), both through 2026-10-14. A repeated persistence
adds zero; native/projection values agree, integrity is OK and foreign-key
checks are clean. This is retained-source validation of the final adapter,
not a claim that the diagnostic transport was added to production.

Final CI outcomes are recorded in the PR. Controlled tests do not substitute
for upstream availability or a new all-source completeness audit.
A new all-source completeness audit is required after deployment. SEC historical
file traversal, Fed OCR, legacy Common Crawl formats and the GDELT named-source
policy remain separate functional work from QA01–QA09.
