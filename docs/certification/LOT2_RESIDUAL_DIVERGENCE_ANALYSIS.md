# Lot 2 residual divergence analysis and native collection correction

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

## Decision

Financial verdict remains **NotCertified / ReleaseEligible=false**. The same ten instruments and 2016-01-01–2026-10-16 window retain 933 daily-close conflicts under the unchanged additive tolerance (0.01 + 1 bp). Numerical corroboration is now available for every case, at different evidence tiers; this does not establish interchangeable closing definitions or authorize a price correction. The configured daily providers remain Twelve Data and Alpaca, in the same priority order. Supplemental references are not additional configured providers.

## BA findings

| Evidence tier | Original conflicts corroborated | Interpretation |
|---|---:|---|
| Primary-venue auction references | 920 | 343 support Twelve Data directly; 577 identify different venues' closing prints |
| Consolidated final regular-session minute | 10 | Numerical support only; minute and daily closes remain distinct conventions |
| Retained supplemental current snapshots | 3 | AAPL 2020-07-09, XOM and GLD 2019-08-12; not original-exchange authority or historical as-known evidence |

NYSE Daily TAQ v3.3 Appendix F identifies Q and T as Nasdaq venue participants for different tapes. The diagnostic now accepts both codes for Nasdaq venue identity, preserves the original code, and rejects conflicting prices across aliases. This reduces auction residuals from 86 to 13. It does not certify tape-specific code conformance. B and X are different venues and are not aliases. The retained TLT and SHY listing transitions still determine the dated primary venue.

The 13 residuals are checked against the exact final regular minute derived from the retained calendar, not a fixed UTC hour. Ten corroborate within the existing tolerance; XOM and GLD have no minute, and AAPL's minute close disagrees. VWAP is never selected because it happens to fit. The last three have numerical support in hash-bound retained Yahoo snapshots. AAPL's quoted 95.75250244140625 is reconstructed with the later issuer-documented 4:1 split to 383.010009765625. This future-factor reconstruction explicitly has AsKnownAtHistoricalSession=false and cannot enter an as-known backtest.

The daily sources retain their original values. The extra EWJ 2025-12-25 row remains quarantined. Financial selection still rejects incompatible closing definitions, including numerically equal values. Auction, minute and snapshot references never substitute for a daily observation.

## Quant development corrections

The native synchronizer previously treated the second provider as fallback after primary completion. Assets requiring independent reconciliation now plan coverage separately for each configured provider. Complete primary history therefore cannot suppress independent collection. Coverage counts distinct eligible providers per expected session and requires current catalog lineage with dated instrument and provider-symbol mappings. Stale-catalog observations remain retained but do not satisfy the current quorum. Missing independent input keeps acquisition incomplete; repeated collection is idempotent. Existing single-provider behavior and canonical priority are preserved.

SQLite observation capture now uses the injected TimeProvider consistently with validation and workflow time, rather than mixing it with the system clock. An as-of query before capture still excludes the observation. The retained Lot 1 synchronizer source is archived and hash-bound without changing its expected baseline hash.

Diagnostic scripts validate capture requests, hashes, calendar windows and completeness, preserve raw source codes, and return a financial hold. No tolerance, source-authority requirement, qualification gate or C# coverage denominator is weakened.

## Validation

Meaningful regression tests failed against the earlier synchronizer (three independent-collection cases) and earlier capture-clock behavior before the fixes. Five new NUnit cases pass using real isolated SQLite databases. Local results: 566 integration, 217 certification, 281 unit and 120 Python tests pass. Full solution Release builds with zero warnings and errors; Debug and clean CI outcomes are recorded separately when completed. Both blocking 80% production coverage gates remain unchanged.

An isolated native replay of the actual retained corpus stores **54,260** raw observations, **27,130** independent pairs and **27,130** priority-preserving canonical rows. Exactly one closed-session row is quarantined. A second run processes zero rows. Every retained native OHLCV value equals its normalized source, SQLite integrity is checked, and the financial selector continues to reject incompatible input. This is acquisition validation in historical-reconstruction mode, not original historical availability or Windows deployed-corpus operational certification.

## Reproduction and retained evidence

The companion evidence directory `evidence/lot2/residual-divergence-analysis` contains complete classifications, receipts, test summaries and native-replay proof. The separately saved archive additionally includes original raw captures, the isolated native SQLite database and the replay harness. Private credentials and compiled runtime dependencies are excluded.

From the archive's AlgoTrader source directory:

```bash
python3 scripts/audit-lot2-close-references.py --captures ../references --campaign ../daily-campaign --output ../reproduced-auctions
python3 scripts/audit-lot2-residual-minutes.py --auction-audit ../reproduced-auctions/close-reference-audit.json --calendar-capture ../references/calendar-probe.json --minute-directory ../residual --output ../reproduced-minutes.json
python3 scripts/audit-lot2-snapshot-corroboration.py --minute-audit ../reproduced-minutes.json --snapshot-directory ../snapshots --issuer-directory ../residual --output ../reproduced-snapshots.json
```

Exit code 2 is the intentional financial hold for these diagnostics. The acquisition replay harness is retained as source with its compilation response file and proof; it requires .NET 8 and the repository's restored integration dependencies.

## Remaining certification work

Reviewed evidence must establish the intended comparable financial close and authoritative adjudication of the original daily conflicts. Supplemental agreement alone cannot do that. Original-exchange calendar/lifecycle completeness, corporate actions and factor vintages, the exact reviewed qualification package and Windows deployed-corpus recovery remain subject to the existing certification controls. The integrity report remains 34 VerifiedOffline + 10 Partial, with ten P0 blockers; passing technical tests is not financial release approval. This analysis supersedes the earlier report's 847/86 classifications and fallback-only limitation; earlier immutable evidence is retained unchanged.
