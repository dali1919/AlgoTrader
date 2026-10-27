# Relative-learning input qualification

The existing classification corpus contains split-adjusted price returns without dividends. This offline research tool creates a **separate gross cash-distribution return target** and audits four retained fundamental inputs before any new relative-selection model is fitted. It does not change production targets, model artifacts, serving, or coverage gates.

## Run

Python 3.9+ standard library, with IANA timezone data:

```bash
python3 -m unittest discover -s scripts/tests -p test_relative_data_qualification.py
python3 scripts/qualify-relative-learning-data.py \
  DATA_DIRECTORY FEATURE_SNAPSHOTS_JSON EVENT_CAPTURE_DIRECTORY NEW_OUTPUT_DIRECTORY
```

The output directory must not exist. The study is intentionally scoped to the retained twenty-stock panel, with AAPL as its inherited session-calendar anchor, observations starting in January 2006 and completed months strictly before October 2026. It is not a universal exchange-calendar or portfolio engine. Later data campaigns require a versioned sampling-policy change.

`DATA_DIRECTORY` supplies `series.json`, `universe.json`, `sources/manifest.json`, the manifest's SEC files, and original `raw/SYMBOL/chart.json` plus `.capture.json` metadata. `EVENT_CAPTURE_DIRECTORY` supplies `events-manifest.json` and `events/SYMBOL.json`; each manifest item binds symbol, capture timestamp, SHA-256 and capture status. Event captures must use the original price interval and include dividends and splits. The tool verifies the bytes, symbol/currency and calendar and compares refreshed OHLC with the retained bars. It never downloads during tests or qualification.

## Return convention and admission

For a decision at session index `i`, buy at the next session open (`e=i+1`) and finish at the close of `i+63`. Starting with one unit of cash, gross terminal wealth is:

`close[e] / open[e] * product((close[t] + dividend[t]) / close[t-1], t=e+1..i+63)`.

Cash dividends are reinvested at ex-date close, without tax or reinvestment fees. Buying at the ex-date open does **not** earn that day's dividend. Vendor dividend amounts are treated on the same split-adjusted basis as the quoted OHLC; their consistency is checked rather than applying the historical split factor a second time. This is a declared research convention, not actual execution.

Yahoo documents a different adjusted-close multiplier: historical prices are scaled by `1-dividend/previousClose`. Consequently an adjusted-close ratio is not exactly the cash-reinvestment return above. Both current and retained adjustment-factor jumps are checked against this vendor convention. The fixed maximum absolute log error is `2e-5` (approximately 0.2 bp); the CLI permits a stricter tolerance, never a looser one. This tolerance was not optimized against prediction results.

Capital distributions and unexplained adjustment jumps quarantine crossing return windows. Vendor split ratios whose numerator or denominator is not an integer in 1..10 require review as potentially synthetic adjustments. This is a conservative review heuristic, not a claim that every large ratio is a spin-off or every small ratio is an ordinary split. Examples include the vendor's IBM 1046:1000 and ABT 10000:4798 adjustments: issuer announcements describe distributions of Kyndryl and AbbVie shares, respectively, rather than ordinary changes in the number of parent shares. No exceptions are whitelisted here.

An unreviewed nonstandard action also blocks an otherwise eligible input row when it falls in the preceding 252-session feature lookback. A return window starting after the adjustment does not itself cross it; its input lookback can still require review. Unknown noncash actions not visible in vendor factors remain a limitation.

Every row carries the new target identity. `priceReturn`, `cashReinvestmentReturn` and `vendorAdjustedProxyReturn` are distinct fields. The legacy-style three-class comparison subtracts 20 bp only as a **label-impact diagnostic**; it does not evaluate a classifier, claim a gain or turn overlapping labels into a portfolio. No relative-to-benchmark target has yet been constructed by this command.

## Fundamental audit

The independently replayed inputs are `RevenueYoY`, `NetMargin`, `CfoToAssets` and `Accruals`. Annual or four contiguous-quarter flows, positive denominators, mean current/prior-year assets and the existing 180-day age ceiling are replayed from retained dependencies. Zero remains a valid number; missing values stay missing.

Relevant dependency values and publication-day conventions are also traced to the SHA-bound original SEC Company Facts. The replay verifies issuer identity, alias priority within each accession/period, cumulative-flow differences and total operating cash flow reconstructed only when both continuing and discontinued components exist for the exact period and accession. Continuing cash flow alone is not treated as total cash flow.

Publication eligibility is strict `AvailableFrom < DecisionAt`. The inherited convention makes a filing available after its filing date ends in New York, including daylight saving. This audit does **not** verify accession acceptance timestamps or claim historical real-time ingestion. Formula agreement does not establish that a missing mapping can safely be filled or that restated accounting measures are economically comparable.

## Executed corpus result — 27 October 2026

- 20 completed event captures; 1,699 cash-dividend events and nine nonstandard vendor split events on five issuers.
- 108,843 original price bars unchanged against refreshed OHLC. Maximum adjustment log error below `1.30e-6`, within the fixed `2e-5` policy.
- 4,836 mature monthly label windows; 20 return windows quarantined. An additional input-lookback condition flags 81 rows; these counts overlap and must not be added as disjoint exclusions.
- Four fundamental formulas replayed on all 102,620 snapshots: maximum absolute error zero, including agreement on missingness. 1,404,261 relevant dependency references cover 11,355 unique trace keys; raw values and reconstructed availability match, with no future/equal publication dependencies.
- 2,894 rows have all four fundamental inputs; 2,839 pass the combined scoped research-input conditions. In 2024–June 2026, 579/600 rows pass, including all 240 external rows.
- Cash distributions change 226 of the old-style monthly classes. Among return windows passing the action checks, the mean cash-minus-price return is 67.58 bp. This is a target-definition effect, not a predictive performance improvement.
- A separate log-wealth implementation recomputes all 4,836 cash-return labels, maximum absolute difference `3.11e-15`, including 39 entry ex-dates whose dividends are excluded.

Initial output without the nonstandard-action review was superseded after inspecting vendor pseudo-splits and issuer documentation. No predictive models were fitted, no test returns were used to choose a model, and the adjustment-error tolerance was not relaxed. Only the final version with action quarantine is accepted.

## Outputs and limits

`policy.json` binds the input and audit-source hashes. `target.json` defines and identifies the separate target. CSVs retain issuer/action diagnostics and every mature monthly observation with return, formula and input-admission flags. `summary.json` records scoped counts, errors and limitations. Failed rows are retained for inspection, not silently dropped from the record.

This supplies **conditional research inputs**, not an independent data certificate or a validated investment strategy. Historical survivorship selection, a single price vendor, unverified noncash actions, no delisted proceeds, unqualified volumes/capacity and previously examined test periods remain. Filtering a historical panel is not a reconstruction of historical investability. Common-panel construction, sector checks, portfolio holdings/cash/costs and genuinely future confirmation are required separately. A prospective fixed universe can be registered before future results; it does not undo historical training selection.

### Primary references

- Yahoo adjusted-close convention: https://in.help.yahoo.com/kb/adjusted-close-sln28256.html
- SEC API scope and XBRL history: https://www.sec.gov/search-filings/edgar-application-programming-interfaces
- IBM distribution FAQ: https://www.ibm.com/investor/services/faqs-about-the-kyndryl-holdings-inc-distribution
- Abbott distribution announcement: https://abbott.mediaroom.com/2012-11-28-Abbott-Board-of-Directors-Approves-Separation-of-AbbVie-and-Declares-Special-Dividend-Distribution-of-AbbVie-Stock
