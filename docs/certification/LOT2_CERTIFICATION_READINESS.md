# Lot 2 certification readiness — 2026-10-19

> Current decision: [Lot 2 is certified for its declared reference scope](README.md), including the retained market corpus and actual Windows WAL recovery. The NotCertified/global operational-intake statements in this document concern the separate global gate or earlier campaign stage. They are not a blocker to using the accepted retrospective R&D scope and do not require recollecting its evidence.

## Decision and exact scope

**NotCertified; ReleaseEligible=false.** The current scope is unchanged: AAPL, XOM,
SPY, QQQ, VGK, EWJ, EWH, SHY, TLT and GLD, 2016-01-01 through 2026-10-16,
HistoricalReconstruction. No instrument, date, tolerance, independent-source quorum,
coverage gate or P0 requirement was removed to obtain a certificate.

The retained operational profile is an unpopulated intake document. All ten bound
claims under `operational/DBR-*.json` are absent and their checksums are null; it
also has no exact-package review. `evidence/lot2/certification-readiness/preflight.json`
records each missing claim, rather than stopping at the first missing approval.
Existing partial research, incident and synthetic recovery evidence is retained;
these are not substitutes for the absent complete operational package.

## Financial qualification correction

The operational verifier previously compared currency, interval and adjustment but
omitted the daily-close convention. As a result, numerically equal exchange EOD
and consolidated daily values could pass DBR-018 while native selection correctly
rejected them. It also accepted unknown or absent close definitions. The verifier
now requires the same explicit recognized convention on both observations.

Two additional negative controls showed that a future-dated factor inventory could
pass DBR-017 when both copies matched and the claimed eligible set was empty, and
a future-dated review could pass profile validation. Both now fail closed.

Five new qualification tests reproduced seven failing assertions/subcases before
correction; all 24 qualification tests pass afterwards. Five further preflight
regressions check unreviewed intake diagnostics, invalid scope/kind, path escapes,
input preservation and the non-certifying CLI exit code. The complete Python suite
passes 130 tests. Red and green logs are retained alongside the readiness report.

## Current publisher definitions

Original current publisher-page captures and checksum receipts are retained in
`evidence/lot2/certification-readiness/provider-documentation/`. They establish
current documented product behavior only; they do not establish historical
price correctness, publication vintages or original-exchange authority.

- [Alpaca aggregation FAQ](https://docs.alpaca.markets/us/docs/market-data-faq):
  daily bars aggregate trades by New York date, with tape/condition-specific update
  rules, including corrected consolidated-close handling. This does not establish
  equivalence to a primary exchange's official daily close for each historical row.
- [Twelve Data data issues](https://support.twelvedata.com/en/articles/5183240-problems-with-data):
  the publisher describes its daily data as exchange EOD and warns that aggregation
  methods differ across providers. This supports keeping the product definitions
  separate, not accepting every historical quote as correct.
- [Twelve Data adjustment overview](https://support.twelvedata.com/en/articles/5179064-are-the-prices-adjusted):
  the general overview describes split-adjusted daily data. It does not independently
  prove a particular historical `adjust=none` response or its factor vintages.

The original 933 discrepancy cases therefore remain subject to comparable-close
adjudication. The existing auction/minute/snapshot corroboration is not promoted
into a comparable daily-price reference or a historical-as-known claim.

## Evidence required to finish

| Requirement | Missing operational evidence |
|---|---|
| DBR-006 | Complete independent dated listing/delisting/ticker identities for the ten instruments. |
| DBR-007 | Explicit dated universe/membership records and their original publications. A fixed research sample is not historical index membership. |
| DBR-015/016 | Complete independent splits/distributions and retained raw/adjusted prices, with declared reinvestment/FX conventions over every session. |
| DBR-017 | Actual retained provider/factor vintages and availability metadata. Current downloads cannot reconstruct historical capture times. |
| DBR-018 | Aligned independent daily observations with the same documented close definition, unchanged reviewed tolerances and resolved discrepancies. |
| DBR-023/026 | Complete independently sourced calendar/lifecycle history across all applicable venues and years, including revisions and capture provenance. |
| DBR-070 | Exact deployed database/content/service inventory, approved RPO/RTO and a measured full-corpus restore, startup and native reread receipt on Windows. |
| DBR-074 | Hash-bound original incident package, unavailable-log reasons where applicable, unresolved-cause tracking and the successful actual recovery evidence. |

Original daily and auction captures were recovered from the earlier retained
investigation archive (SHA-256 recorded in `recovered-corpus-replay.json`). Offline
replay reproduced 54,261 raw observations and all 933 conflicts with no acquisition
errors. Auction diagnostics independently reproduced 343 direct supports, 577
other-venue matches and 13 residuals. No later minute/snapshot raw captures were
recovered; the earlier missing-bytes disclosure is narrowed by this recovery.

Native re-ingestion reconstructed 54,260 observations, 27,130 independent pairs
and 27,130 priority-preserving canonical rows, with one closed-session quarantine,
zero repeated additions and financial rejection of incompatible definitions. A
Linux market-only backup/restore matched schema, logical content and integrity.
This does not close the complete Windows deployed-inventory requirement. The
current-clock replay harness used the retained provider calendar plus two explicit
weekend rows outside the reviewed scope; those derived rows are not independent
exchange-calendar qualification.

Provider credentials are absent in this runtime. Missing factor/capture vintages
and full deployed inventory cannot be regenerated from summaries or current
publisher pages. Preflight and normal qualification retain the exact same scope
and assertions when the complete operational package becomes available.

## Subsequent Yahoo reference increment

The later user-authorized Yahoo vendor-EOD rule resolves the raw-close numerical
block for the declared current-vintage HistoricalReconstruction dataset: 27,130
prices qualify, all 933 original conflicts corroborate Twelve Data and one closed
session remains quarantined. The new explicit .NET reference selector validates
original captures and keeps original observations. See
[scoped price qualification](LOT2_YAHOO_REFERENCE_QUALIFICATION.md).
This supersedes the earlier absence of a usable full-window independent price
reference. The unchanged global ten-claim operational intake and global release
verdict must not be confused with this narrower executable price qualification.
