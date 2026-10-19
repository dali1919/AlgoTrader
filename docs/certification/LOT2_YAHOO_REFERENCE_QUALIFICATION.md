# Lot 2 — Yahoo vendor-EOD reference qualification

## Decision

**Daily raw-close reference qualification passes for the exact reviewed current-vintage
HistoricalReconstruction scope.** All 27,130 expected prices (2,713 sessions for each
of ten instruments) agree between Twelve Data and Yahoo after reversing Yahoo's
split-only price base. All 933 Twelve Data/Alpaca conflicts are numerically resolved
in favor of the retained Twelve Data close under the unchanged additive tolerance.
One EWJ closed-session observation remains quarantined. No unresolved expected
price remains in this campaign.

This decision covers vendor-EOD raw prices for AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH,
SHY, TLT and GLD, 2016-01-01 through 2026-10-16. It does not grant the global Lot 2
certificate, original-exchange authority, historical-as-known availability,
adjusted-return, complete historical-universe/calendar or deployed-recovery
qualification. `PriceReferenceQualified=true` and `ReleaseEligible=false` are
separate machine-readable fields.

## Applied rule

Rule version: `twelvedata-yahoo-vendor-eod-raw-reconstruction-v1`.

1. Retain the original daily-provider and Yahoo response bytes and capture receipts.
   The expected package SHA-256 is supplied separately; it is not trusted merely
   because the package contains its own hash.
2. Collect Yahoo with yfinance 1.7.0, `auto_adjust=False`, `back_adjust=False`,
   `repair=False`, `rounding=False`, `actions=True`, `keepna=True`. Cookie/crumb
   authentication data is not retained in receipts.
3. Use Yahoo's `Close`, never `Adj Close`, as the price reference. Yahoo's OHLC is
   already split-adjusted even with auto adjustment disabled. Reconstruct the
   historical raw close by multiplying the quote by every captured split ratio
   whose effective exchange-local date is strictly after the price session.
   AAPL's 4:1 and EWJ's 1:4 reverse split are handled without symbol-specific price
   exceptions. Ex-date prices are not multiplied by that day's split. Dividends
   never enter this price conversion.
4. Select the original Twelve Data observation only if it agrees with the
   reconstructed Yahoo value within `0.01 + 0.0001 * abs(TwelveDataClose)`.
   Reject missing reference sessions, mismatches and altered input bytes. Do not
   round, repair, widen tolerances or fall back to whichever provider happens to fit.
5. The comparable financial evidence pair is **Twelve Data + retained Yahoo**.
   Alpaca's consolidated daily close remains a distinct diagnostic product; its
   disagreement is retained, not relabeled as an exchange EOD close. This does not
   establish that Alpaca's own product is incorrect.
6. Require exact instrument, USD currency, exchange-local session, catalog/source
   symbol and immutable primary-content bindings. The reference snapshot and raw
   captures must be available by the supplied knowledge cutoff. The optional
   native selector accepts only explicit `HistoricalReconstruction` and the
   two-source raw-price policy; it cannot certify strict historical observation or
   adjusted returns.

## .NET application

`YahooReferenceQualifiedMarketSelector.Select` accepts original native revisions,
the current asset policy/catalog, the exact reference-package bytes and externally
supplied expected SHA-256, plus the captured Yahoo response bytes indexed by hash.
It reparses the raw Yahoo response and recomputes splits/prices in .NET; it does
not trust a Python-selected price or fabricate Yahoo OHLCV observations.

The result contains the unchanged primary observations, rule version and package
hash. Native revision and dated catalog checks remain in force. The existing
`StoredMarketRevisionSelector.Select` and ordinary live selection retain their
original strict comparable-provider behavior. Using the new qualification is an
explicit call; no live Yahoo provider, Python dependency in .NET, database price
rewrite or automatic production configuration switch is introduced.

The actual retained native corpus was read through the production repository,
with the stored dated catalog, and selected through this API. All 27,130 returned
observations are exactly equal to the original Twelve Data observations. The
companion `native-selection.json` binds the exact reference snapshot checksum.

## Results by instrument

| Instrument | Qualified sessions | Original provider conflicts resolved |
|---|---:|---:|
| AAPL | 2,713 | 32 |
| XOM | 2,713 | 5 |
| SPY | 2,713 | 585 |
| QQQ | 2,713 | 17 |
| VGK | 2,713 | 71 |
| EWJ | 2,713 | 80 |
| EWH | 2,713 | 16 |
| SHY | 2,713 | 3 |
| TLT | 2,713 | 26 |
| GLD | 2,713 | 98 |
| **Total** | **27,130** | **933** |

## Validation and reproduction

The new behavior has 11 Python tests and 20 NUnit cases. They cover forward and
reverse splits, ex-date handling, dividend/adjusted-close exclusion, exact tolerance
boundaries, altered bytes, capture availability, invalid identity, changed primary
hashes, unsupported policy/mode and unchanged legacy rejection. The complete local
Python suite passes 141 tests and certification passes 237 NUnit cases. Red/green
proof and the native-corpus replay source are under `evidence/lot2/yahoo-reference/`.

Acquisition requires the optional pinned package; offline audit does not import it:

```sh
python3 -m pip install -r scripts/requirements-yahoo-reference.txt
python3 scripts/collect-yahoo-reference.py --output /new-captures
python3 scripts/qualify-yahoo-close-reference.py --campaign /retained/daily-campaign --yahoo-captures /retained/yahoo-reference --native-database /retained/native-source-validation.db --output /reproduced
```

The audit expects the hash-bound complete `provider-calendar-days.json` alongside
Yahoo captures; it comes from the earlier retained calendar replay and is a
vendor-calendar crosscheck, not original-exchange calendar qualification.
The saved data package retains raw captures, primary campaign inputs, native SQLite
checkpoint, complete per-session cases, selected prices, reference snapshot and
checksums. It contains no credentials or compiled dependencies.

Publisher methodology: [yfinance price adjustment](https://ranaroussi.github.io/yfinance/advanced/price_adjustment.html),
[yfinance history parameters](https://ranaroussi.github.io/yfinance/reference/yfinance.price_history.html),
and [Yahoo adjusted-close methodology](https://help.yahoo.com/kb/SLN28256.html).
Current publisher statements do not retroactively establish historical publication
or capture vintages.
