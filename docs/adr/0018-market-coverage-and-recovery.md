# ADR 0018: Reference market coverage, quarantine and projection recovery

## Scope

First acceptance-remediation block following the PR #22 live-data report: BA02–BA04 and the market portion of BA01. The common coverage contract still needs propagation to Fed, GDELT and Common Crawl in their subsequent blocks. No change to forecasting, trading, provider priority or SQL abstraction boundaries.

## Coverage contract

`MarketAssetCoverage` exposes `coverageStatus`, `coverageBasis`, `projectionsReconciled` and `projectionMissingSessions`. A complete claim requires a covering independent reference calendar, every expected closed session, no unexpected sessions, and reconciled Risk/Historical projections. Peer observations can guide retrieval but never certify completeness. Missing calendar warnings remain visible on unchanged replays.

`MarketHistorySyncResult` exposes `coverageStatus`, `retrievalStatus`, `usabilityStatus`, `reconciledHistoricalRows` and `quarantinedBars`. A reference window containing no open sessions has complete coverage and `retrievalStatus=empty`. Failed collection with no observations is `failed`; uncertified or incomplete coverage is `partial`. Provider diagnostics remain separate from final coverage: successful fallback can restore complete coverage despite an earlier provider failure.

The target remains the preceding UTC date. Operators must supply an independent, versioned calendar covering the requested range through the existing `/api/calendars` contract. No weekday-only or inferred calendar is silently promoted to an official exchange calendar. Instrument/proxy configuration determines which calendar applies.

## Backfill and recovery

Requests are split into nonoverlapping windows of at most 3,650 calendar days, below a 5,000-row daily-series response. Twelve Data explicitly requests `outputsize=5000`. Catalog mapping boundaries remain in force. Each window is persisted before the next request; cancellation or a later request failure retains earlier commits.

Missing leading history is requested before inferred internal gaps. With a reference calendar, the earliest missing expected session selects the next starting point. Without one, retained boundaries guide incremental retrieval with a small overlap, but coverage remains uncertified. This does not certify provider entitlement to unavailable history or eliminate future revision polling needs.

Risk remains the authoritative full-OHLCV projection. Before collection, missing Historical rows and differing close/provider projections are repaired from retained Risk bars. A Historical orphan cannot reconstruct missing OHLCV: its date instead participates in targeted Risk retrieval and prevents certification until reconciled. Counts reflect each committed write even if the second database fails. This is recovery across independent databases, not a distributed transaction.

## Durable quarantine

`IMarketBarRejectionStore` is an Application port selected with the Risk provider. Its SQLite adapter retains rejected raw bar payload, reference-calendar version in the reason, observation time and session identity. Existing active Risk bars are removed in the same local transaction as their quarantine record. Immutable market revision rows remain retained for audit; native/revision window readers exclude quarantined sessions once the rejection is known at the relevant cutoff.

The Historical port offers `QuarantineBarsAsync`: the original projection and reason are retained before its matching active row is removed, in one local transaction. Historical cleanup is independently retryable after a stop between database commits. Both incoming and existing off-calendar rows are covered. A reference-calendar rejection requires a durable Risk quarantine store; no silent discard is permitted.

A release/review workflow for a subsequently corrected calendar is outside this increment. Quarantines remain conservative and auditable; operators must not assume that importing a different calendar automatically releases historical quality decisions. Exact frozen-source replay retains original immutable evidence.

## Acceptance evidence

NUnit acceptance tests use two real isolated SQLite databases and fake only the external history provider. Red checks reproduced false complete claims without reference calendars, 5,000-row truncation, missing Historical projection, a redundant request for a fully closed reference window, preexisting off-calendar rows, loss of resume progress, and incorrect committed-write counts after a Historical failure.

Green checks cover a 6,001-day history, bounded requests, later-window failure and restart, durable incoming/existing quarantine, native/revision exclusion, single-asset Risk gap repair without Historical duplicates, local Historical repair without network, and an injected SQLite trigger failure between the Risk and Historical commits. A complete reference calendar and an uncertified inferred calendar remain distinct.

Local compilation uses the retained .NET 8 Roslyn compiler with warnings as errors and the retained NUnit runner. Standard CLI restore/build are blocked by missing NuGet cache and process-information failures in this environment; CI remains authoritative for standard Release/Debug builds, formatting and the unchanged 80% global/changed-source coverage gates. No live-provider replay of the revised implementation has yet been performed. Do not reuse the pre-fix live report as evidence that these fixes pass live acceptance.
