# Optional adjusted closing prices

> Current qualification: [Lot 2](certification/README.md) validates explicit split-only and gross event-close reinvestment calculations on the retained fixed basket. This earlier adjusted-field increment remains a separate contract: the optional vendor quote does not automatically change Close-consuming research/backtest paths or prove strict historical availability. Historical validation counts below describe this increment, not the latest accepted full CI.

## Decision and scope

Keep the existing OHLCV series and all current calculations unchanged. Add a separately identified adjusted close for ingestion, inspection and immutable source evidence. Do not silently substitute it into research, risk, historical projections or execution prices.

The current Twelve Data daily adapter requests `adjust=all`; Alpaca requests `adjustment=all`. Their existing Close values must not be retroactively described as raw prices. Fetching a genuine raw/adjusted pair would require another explicitly configured request or a provider response containing both. This increment does not change request parameters, increase API calls, reconstruct corporate actions, or claim that existing data is now raw.

## Contract

`MarketBarInput` and `NativeMarketObservation` add two optional properties:

| Property | Contract |
|---|---|
| AdjustedClose | Nullable finite positive double; never inferred from Close |
| AdjustedCloseBasis | Nullable string; SplitAdjusted or SplitAndDividendAdjusted |

Both properties must be supplied together or omitted together. The basis describes only the separate adjusted close; the existing Adjustment describes the OHLCV series. SplitAndDividendAdjusted means a provider-adjusted price convention, not a complete portfolio total-return accounting engine. Provider, source identity, payload hash and capture time remain attached to the same observation.

An adjusted close can lie outside the original bar's high/low range. It is not inserted into the OHLC envelope and does not cause the raw bar's range to be recomputed. Invalid adjusted metadata rejects the whole batch before writes.

For example, the existing bulk API accepts:

```json
[
  {
    "symbol": "EXAMPLE",
    "timestampUtc": "2025-01-02T23:00:00Z",
    "open": 100,
    "high": 102,
    "low": 99,
    "close": 101,
    "volume": 1000,
    "provider": "ExampleProvider",
    "adjustment": "Raw",
    "adjustedClose": 50,
    "adjustedCloseBasis": "SplitAndDividendAdjusted"
  }
]
```

Legacy JSON without the new fields remains accepted. Null fields are omitted on serialization, preserving legacy market payload hashes and existing JSON shapes. Non-null fields enter the immutable payload hash: changing either the quote or its convention is a genuine revision. Historical revision rows are not rewritten or rehashed. Rebuild all application assemblies when deploying the extended positional records; compatibility is at the source/data/API level, not a promise of binary compatibility with previously compiled consumers.

## Storage and lifecycle

The new checksum-tracked `market-adjusted-close` version 1 migration adds two nullable columns to MarketBars. It preserves existing OHLCV values, keys and rows and supplies no historical adjusted-price backfill. SQL constraints enforce positive finite values and the paired allowed convention. Existing migration scripts and their checksums remain unchanged.

Startup initializes the schema after the normal database bootstrap and integrity preflight. Repository reads/writes can also initialize it for isolated or legacy callers; initialization requires a writable database. Subsequent calls on that repository reuse the initialized schema.

Canonical updates and immutable revisions remain in the same transaction. An adjusted-only correction increments Updated; an exact replay increments Unchanged and appends no revision. InsertMissing continues to preserve the existing canonical provider while retaining another provider's quote as a separate immutable observation. A full Upsert that omits adjusted fields clears the old canonical adjusted quote, including when raw prices are equal: omitted fields mean the incoming observation carries no adjusted quote. Earlier adjusted observations remain in the revision journal. There is no implicit patch or cross-provider enrichment.

Both legacy transfer paths are covered: a native database backup retains the new migration ledger entry; transfer into an existing Risk database copies the optional columns when present and uses nulls for older source schemas. Incomplete paired source columns are rejected. Existing target canonical prices are not overwritten by legacy transfer, and source files are not modified.

## Providers and research

The Alpha Vantage weekly parser accepts the documented Weekly Adjusted Time Series format and reads `5. adjusted close` separately from `4. close`, with volume from `6. volume`. The existing weekly request remains TIME_SERIES_WEEKLY, so this change alone does not start fetching adjusted weekly data. Twelve Data and Alpaca request profiles are also unchanged. A provider without a separate adjusted quote leaves the optional fields absent.

The authoritative adjusted quote is exposed through canonical reads, revision reads and native source-version reads. StrictObservedAsOf still filters capture time; HistoricalReconstruction remains an explicit separate policy. A quote downloaded today cannot thereby be certified as known at its historical bar date. No adjustment-vintage or corporate-action point-in-time reconstruction is introduced.

The close-only historical cache and current research/risk calculations continue consuming Close. Some existing prediction records use the legacy property name AdjustedClose for their input scalar; this increment neither renames that contract nor treats the name as evidence of a verified adjustment convention. Switching calculations to the new optional quote requires a separate explicit selection policy with uniform series coverage and adjustment conventions.

## Validation

TDD before implementation: 21 targeted cases ran, with 17 expected failures and four existing protections passing. A second red check exposed both legacy transfer cases: duplicate-column migration after backup and lost adjusted values when copying into an existing Risk database. These were corrected without changing prior migration checksums.

Regression cases cover legacy serialization and checksums, old-schema migration, restart, quote-only corrections, replay, reversion, provider priority, missing adjusted values, invalid/nonfinite prices and missing/invalid conventions, concurrent writes, atomic rollback, payload tampering, capture-time filtering, actual HTTP round trips and adjusted Alpha Vantage payloads. The stored-research cutoff regression runs both with and without an adjusted quote and verifies that the existing Close-based result remains unchanged.

Final local result: 883 NUnit cases passed (545 integration, 281 unit, 30 architecture, 22 ingestion and five document-processing), including 31 additional cases compared with the preceding 852-case baseline. Five coverage-script unit tests also passed. A real HTTP request persisted 100,000 adjusted quotes across 100 synthetic assets from 1900; exact replay changed zero rows, a one-bar correction changed one row, and a 100,001-record request returned 413. Independent SQL checks confirmed 100,000 canonical adjusted quotes, 100,001 immutable versions after the correction, native integrity_check=ok and no foreign-key violations. See [data-minimized acceptance evidence](validation/2026-10-16-adjusted-close/acceptance-summary.json).

Normal solution build, integration test and coverage entry points must still pass in CI. The local SDK CLI remains blocked by the runtime's Process.GetStat error; local tests use direct Roslyn compilation with warnings as errors and the retained NUnit engine. Do not infer measured coverage from passing test counts. The existing global and changed-source 80% coverage gates remain blocking and unchanged.

## Provider references

- [Alpha Vantage weekly adjusted response](https://www.alphavantage.co/documentation/#weeklyadj)
- [Alpaca historical stock bars and adjustment modes](https://docs.alpaca.markets/us/reference/stockbars)
- [Twelve Data adjustment modes](https://github.com/twelvedata/twelvedata-java/blob/main/docs/MarketDataApi.md)
