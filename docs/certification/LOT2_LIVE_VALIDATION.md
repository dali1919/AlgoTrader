# Lot 2 local live-data validation — 2026-10-18

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

**Verdict: NOT CERTIFIED. ReleaseEligible: false.**

The campaign executed locally on the configured ten-instrument 2016-01-01–2026-10-16 scope. Authentication/collection and the technical tests passed; financial data reconciliation did not.

## Executed campaign

- 54,261 normalized raw daily observations; ten instruments at both suppliers; no collection failure.
- Twelve Data: two bounded batch requests after safe coalescing, respecting the eight-credit minute window. Alpaca: all three SIP pages retained.
- 27,130 common provider/session pairs. QA screening found 1,174 close discrepancies above max(USD 0.01, one basis point of reference close).
- The actual .NET research selector was executed on every common pair: 933 rejected and 26,197 accepted under its existing additive allowance (USD 0.01 + one basis point of primary close). These are different explicit thresholds.
- One additional Twelve Data EWJ bar appears on 2025-12-25 (close USD 81, volume 1,767,593); the retained NYSE 2025 calendar marks Christmas closed.

| Instrument | Twelve Data sessions | Alpaca sessions | QA discrepancies | Production-policy rejections |
|---|---:|---:|---:|---:|
| AAPL | 2713 | 2713 | 36 | 32 |
| XOM | 2713 | 2713 | 5 | 5 |
| SPY | 2713 | 2713 | 722 | 585 |
| QQQ | 2713 | 2713 | 29 | 17 |
| VGK | 2713 | 2713 | 75 | 71 |
| EWJ | 2714 | 2713 | 83 | 80 |
| EWH | 2713 | 2713 | 17 | 16 |
| SHY | 2713 | 2713 | 3 | 3 |
| TLT | 2713 | 2713 | 43 | 26 |
| GLD | 2713 | 2713 | 161 | 98 |

## Diagnostic examples

- SPY 2020-03-12: Twelve Data 248.11 vs Alpaca daily SIP 255.24.
- XOM 2020-03-12: 37.18 vs 39.23.
- GLD 2020-03-12: 147.78999 vs 150.44.
- A second short Alpaca daily request reproduced these values. An independent minute-endpoint query at 19:59 UTC returned 248.10, 37.189 and 147.85 respectively, while the retained last extended-session minute also differed from the daily close. The discrepancy is not explained by a simple numeric rounding issue; no root cause or universally authoritative supplier is inferred.
- Different closing-price/aggregation conventions or source defects require investigation against appropriate independent official close facts. No tolerance was increased and no source row was replaced.

## Technical validation

- 197 certification and 545 integration NUnit tests passed using VSTest.
- Six separate native live-data guard NUnit tests passed, including the all-pairs loop; three retained PR28 corrupted-base startup/preservation tests passed.
- 94 Python tests passed, including five new collector/normalization/comparison tests. Nineteen qualification contract tests are included in that Python suite and were also rerun separately; they are not counted twice.
- Three fresh retained DV01 Linux component restore/reopen cycles passed over 935,828 rows / 90 tables. Durations including component reopen: 14.728s, 16.968s, 13.585s.
- The four-domain production-schema fixture drill also passed. The retained DV01 corpus includes reconstructed and synthetic lineage; it is not a full Windows deployment qualification.

## Remaining qualification

| Requirement | Evidence outcome |
|---|---|
| DBR-006 | Partial: full independent lifecycle reference package not collected |
| DBR-007 | Partial: fixed sampled universe configured; independently sourced dated membership package missing |
| DBR-015 | Partial: raw-price collection does not qualify complete split/adjusted-return references |
| DBR-016 | Partial: complete independent dividend and reinvestment reference package missing |
| DBR-017 | Partial: current captures do not establish historical adjustment-factor vintages |
| DBR-018 | FailedLive: 1174 QA price discrepancies, including 933 exceedances confirmed by production selection policy |
| DBR-023 | Partial with live anomaly: EWJ primary series contains Christmas 2025; full-window timezone/session qualification remains incomplete |
| DBR-026 | Partial: retained 2025/2026 calendar checks pass; complete independent 2016–2026 calendar package missing |
| DBR-070 | Partial: three Linux component recovery cycles pass; full target Windows application/corpus qualification not established |
| DBR-074 | Partial: three retained-corruption preservation tests pass; original cause unresolved and full operational recovery receipt missing |

The formal operational intake was executed on the generated profile and rejected it because an exact reviewed, complete evidence package is not supplied. The known live discrepancies independently prevent release. The ten remaining requirements are not declared certified by successful technical tests.

## Evidence and reproduction

Raw provider captures, sanitized request receipts, normalized observations, every price discrepancy, hashes, diagnostic requests and fresh test/recovery outputs are included in this archive. No API secrets are included.

```sh
python3 scripts/lot2_live_campaign.py --secrets-file /external/runtime-secrets.json --output /external/lot2-full-campaign
python3 -m unittest discover -s scripts/tests -v
```

Capture cache receipts bind public request parameters and SHA-256. The native guard source is retained as `source/LivePriceGuardValidation.cs.txt`; it requires the retained corpus through `LOT2_LIVE_DIRECTORY`. No assertion of current-source full native ingestion, official close equivalence, historical factor vintages or full Windows recovery is made.

Reference for the 2025 closure: https://www.nyse.com/publicdocs/ICE_NYSE_2025_Yearly_Trading_Calendar.pdf
Alpaca bar aggregation documentation: https://docs.alpaca.markets/us/docs/market-data-faq
