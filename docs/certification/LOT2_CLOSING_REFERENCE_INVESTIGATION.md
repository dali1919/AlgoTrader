# Lot 2 closing-reference investigation

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

## Outcome

The remaining software comparison defect is fixed. Full financial qualification remains blocked by provider facts and incomplete authoritative evidence. Do not report 847 corroborated observations as 847 approved price corrections.

The same ten instruments and 2016-01-01–2026-10-16 scope are retained. No tolerance, universe or date-window waiver was made. Eighteen complete, hash-bound Alpaca SIP auction pages and a US trading calendar were retrieved using the current credentials. The immutable daily captures are unchanged.

## Results on the original 933 conflicting daily pairs

| Classification | Pairs | Meaning |
| --- | ---: | --- |
| Different closing venue prints | 545 | Twelve Data matches the declared primary auction; Alpaca daily close matches another venue's closing print. |
| Primary auction supports Twelve Data | 302 | The primary auction corroborates Twelve Data; the daily aggregate's exact construction is not established. |
| Missing or ambiguous primary auction | 77 | A unique, verified primary reference cannot be selected. No alternate venue is substituted. |
| Primary auction disagrees with Twelve Data | 9 | Both sources must be investigated; primary-provider priority does not settle financial truth. |

The auction endpoint is a distinct source product. Across the complete available primary-auction series, 113 comparisons disagree with Twelve Data, including sessions where the two daily providers agreed. Consequently, replacing daily closes with auctions is not a valid general fix. Eleven XOM sessions contain conflicting primary prints across the full series. Historical Nasdaq exchange-code normalization also needs provider confirmation: current `Q` metadata cannot silently authorize every historical `T` print.

Nasdaq publisher notices confirm TLT moved from NYSE Arca to Nasdaq on 2016-02-02, and SHY on 2017-08-02. The configured dated transitions now drive reference selection; today's listing venue is not extrapolated across those known changes. This is not a complete lifetime or listing-history certificate for all instruments.

## Calendar and source integrity

The provider calendar contains 2,713 expected sessions. Neither daily provider omits an expected session for any instrument. Twelve Data has one additional EWJ observation on 2025-12-25, which remains quarantined. The calendar matches all 654 dates overlapping the retained 2025 and 2026 publisher snapshots, including regular and early closing times. Its provider-level coverage does not replace complete original-exchange authority and publication/capture qualification.

The auction endpoint additionally contains an opening-only record on Saturday 2024-07-20 for each instrument. These ten records contain no closing auction and are not accepted as closing references. The evidence retains them explicitly rather than treating a successful HTTP response as proof of a valid exchange session.

## Corrections

- Optional `CloseConvention` travels with source bars through the SQLite revision payload and native observation reader. Null fields remain omitted, preserving legacy payload checksums.
- The reconciliation selector rejects different or unsupported definitions even when prices happen to agree. Certification sets `RequireKnownCloseConvention=true`; legacy unknown definitions are rejected under that policy. Legacy profiles retain their prior null-field behavior. Selector policy version is v6.
- Actual adapter responses identify `ConsolidatedDaily` for Alpaca bars and `ExchangeEndOfDay` for Twelve Data. These labels describe the source product, not a guarantee that every quote is correct. No daily bar is relabeled as a primary auction.
- The campaign reports numerical agreement separately from comparable close definitions. Neither numerical agreement nor an auction diagnostic can authorize release.
- The reference collector requires complete, contiguous pagination, matching request receipts and source hashes. Selection uses the declared venue and dated listing history, never whichever price is closest to the desired result. Missing, conflicting, invalid and duplicate references fail closed.
- Publisher transport now preserves an existing URL query. The previous helper appended another question mark, corrupting Nasdaq notice identifiers and receiving HTTP-200 unavailable pages. A regression test reproduces and fixes that behavior.

## Reproduce

```bash
python3 scripts/collect-lot2-auction-references.py --output <captures> --secrets-file <private-credentials.json>
python3 scripts/collect-lot2-auction-references.py --output <captures> --offline
python3 scripts/audit-lot2-close-references.py --captures <captures> --campaign <retained-daily-campaign> --output <audit>
```

The audit deliberately returns exit code 2: this is a financial hold, not a collector failure. It never mutates the retained campaign. Its full result, inputs, receipts, publisher notices, source and validation logs are retained in the accompanying evidence archive. Repository summaries and every original conflicting pair are in `evidence/lot2/closing-reference-investigation/`.

## Validation and remaining work

Local red/green checks: 217 certification, 561 integration, 281 unit and 114 Python tests pass; native SQLite round trips retain the convention; source traceability/integrity and production whitespace checks pass. The affected projects build without warnings. The complete local solution build was attempted and remains limited by unrelated missing NUnit/OpenAPI cache references; a clean GitHub build is required.

Prepared supplier questions are in `LOT2_SUPPLIER_REVIEW.md`. No supplier communication was sent. A provider correction or authoritative definition and applicable historical code mapping is still required for the 86 unadjudicated original cases; the 847 corroborations also require an explicit business convention before any derived series can be approved. The 113 whole-series auction disagreements rule out a blanket conversion.

Original-exchange calendar/lifecycle completeness, corporate-action/return/factor-vintage evidence and reviewed Windows deployed-corpus recovery remain separate qualification blockers. The native synchronizer remains a fallback workflow; these diagnostic references do not automatically make it a two-source ingestion service. Neither supplier responses, review approval nor Windows operational evidence may be invented by the verifier.
