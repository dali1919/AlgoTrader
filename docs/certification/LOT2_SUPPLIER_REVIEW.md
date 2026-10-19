# Lot 2 supplier review package — not sent

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

Scope: AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH, SHY, TLT, GLD; 2016-01-01–2026-10-16; USD, unadjusted daily prices. The complete case inventory is `evidence/lot2/closing-reference-investigation/price-cases.csv`; captured request parameters and SHA-256 values are in `source-receipts.json`. Credentials are deliberately omitted.

## Alpaca

Please confirm the precise historical daily-close construction and correction policy for SIP/raw bars. On VGK 2019-03-06, the daily close is 49.46 while the NYSE Arca closing auction is 53.63; a Nasdaq closing print is 49.46. On EWH 2020-07-22, the corresponding prices are 19.77 and 21.48. We retain 545 original cases where another venue's print matches the daily close and 302 additional cases where the primary auction supports Twelve Data but the daily aggregate differs.

Please identify the historical exchange-code normalization and effective dates applicable to these symbols. The metadata endpoint currently maps Q to NASDAQ OMX and T to NASDAQ Int, while historical auction rows for Nasdaq-listed securities use T. We will not silently equate those identifiers or select a print by price proximity.

Please explain correction precedence for multiple primary closing prints. XOM 2021-05-18 contains an N print at 60.44 and another at 60.43 later that session; eleven full-series XOM sessions contain conflicting primary values. Please provide an authoritative way to distinguish final corrected official closes from other prints.

Please also confirm whether opening-only auction rows dated Saturday 2024-07-20 are production market data or diagnostic/session-test data. They appear for all ten requested instruments and have no closing auction. They are excluded from closing references.

For every affected row, please provide corrected values or an authoritative description of the intended product definition, version/publication metadata and correction lineage. A statement that the endpoint returned HTTP 200 is insufficient.

## Twelve Data

Please confirm the daily `adjust=none` close definition: exchange official close, closing auction, consolidated last eligible trade, or another end-of-day convention, including historical changes and correction lineage.

Please investigate EWJ 2025-12-25, returned as a USD/NYSE Arca daily bar with close 81 and volume 1,767,593 despite the US market being closed. We preserve the original response and exclude the observation from eligible sessions.

Nine of the original 933 conflicts remain inconsistent with the unambiguous declared-primary auction; the case inventory identifies them as `PrimaryAuctionDisagreesWithTwelveData`. Across the whole available series, 113 daily/primary-auction discrepancies exist. Please distinguish legitimate product-definition differences from incorrect quotes rather than assuming the primary-priority provider is authoritative.

Please supply a corrected dataset or documented reference rule with publication/capture provenance. Existing captures will be retained rather than overwritten. Any correction will be replayed against the full scope, the unchanged numerical tolerance and the same session calendar before review.
