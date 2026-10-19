# Lot 2 provider configuration

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

The certification acquisition configuration is `LOT2_PROVIDERS.json`. It is consumed by `scripts/configure-lot2-providers.py`, which generates a daily acquisition plan, a ten-instrument qualification profile and a credential-free access report. It does not change the application's default eight-ETF universe or silently import provider snapshots as certified data.

## Priority by purpose

| Purpose | Priority and convention |
| --- | --- |
| Daily stock/ETF history | Twelve Data first; raw prices (`adjust=none`), annual windows below the 5,000-row cap. |
| Independent daily comparison | Alpaca SIP, raw prices, from 2016; all pages required. No fallback to the single-venue IEX feed. Compare both sources even if the primary already covers the requested dates. |
| Weekly crosscheck | Alpha Vantage weekly adjusted series; never fill daily coverage with weekly bars. |
| Macro and revisions | FRED/ALFRED; rates and yields are not prices of individual bonds. |
| Corporate actions, identities, calendars and memberships | Original issuer, exchange, Treasury and index-administrator references, independently captured and dated. |

This preserves the previously agreed Twelve Data → Alpaca → Alpha Vantage preference while separating daily qualification from supplementary evidence. Price disagreements are not resolved by preference alone. No provider snapshot captured today proves historical factor vintages.

## Configured scope

The active default scope is **2016-01-01 through 2026-10-16**, universe `lot2-current-providers-2016`:

| Symbol | Instrument | Exposure |
| --- | --- | --- |
| AAPL | Stock | Technology equity |
| XOM | Stock | Energy equity |
| SPY | ETF | US large-cap equity |
| QQQ | ETF | Nasdaq-100 equity |
| VGK | ETF | European equity |
| EWJ | ETF | Japan equity |
| EWH | ETF | Hong Kong equity |
| SHY | ETF | Short US Treasury fund shares |
| TLT | ETF | Long US Treasury fund shares |
| GLD | Listed trust | Gold |

All ten have direct symbol mappings at Twelve Data and Alpaca. The plan contains 220 annual daily windows: eleven years × ten instruments × two providers. `Unresolved` is empty for provider routing and common coverage floors; this is not a statement that financial evidence or every expected session is qualified.

This is a fixed research sample of two stocks and eight US-listed funds/trusts. SHY/TLT remain fund shares, and SPY/QQQ remain ETFs; no direct bond or index certificate is inferred. These limitations are carried into the generated qualification profile and its package hash. Its ten evidence requirements remain intact, and `Review` stays unset until the completed evidence package is reviewed.

The original ten-instrument mixed scope since 2000 remains in `LOT2_PROVIDERS.2000.json`. Its missing original LEH, direct index, individual-bond and pre-2016 independent daily references remain explicit. Generate it separately with `--configuration docs/certification/LOT2_PROVIDERS.2000.json`; never describe the active 2016 scope as a validation of that earlier scope.

## Live access checked on 2026-10-18

The active ten-symbol universe was also checked on 2016-01-04 through 2016-01-08. All twenty provider/instrument pairs returned prices successfully. Twelve Data returned four dates through January 7 for its supplied end boundary; Alpaca returned five through January 8. This is an availability sample, not calendar-completeness or numerical reconciliation evidence. Raw captures, their hashes and a sanitized summary are retained in `evidence/lot2/compatible-scope/`.

All four historical credentials were recovered and tested without committing their values:

- Twelve Data: daily AAPL access succeeded, including a January 2000 sample. Direct SPX returned a Pro/Venture entitlement requirement; NDX returned a Grow/Venture requirement. These are the observed account responses, not a promise that buying a plan completes qualification.
- Alpaca: the market-data endpoint returned raw SIP AAPL bars from January 2016 using the supplied paper-account credentials. The paper trading URL is recorded separately and never used to download prices or place orders.
- Alpha Vantage: weekly adjusted AAPL access succeeded; a preliminary capture covered 1999-11-12 to 2026-10-16. Daily premium access is not inferred.
- FRED: CPIAUCSL observation access succeeded. Point-in-time macro research still requires ALFRED vintage queries.

These probes validate authentication and a small sample, not full symbol coverage, every session, corporate-action correctness or an operational release. Retained access/depth summaries are under `evidence/lot2/provider-setup/`.

## Configure and verify

Set `TWELVEDATA_API_KEY`, `ALPACA_API_KEY_ID`, `ALPACA_API_SECRET_KEY`, `ALPHAVANTAGE_API_KEY` and `FRED_API_KEY` in the process environment, or use an external JSON file with those keys. Environment variables override that file. Do not add a credential file to Git.

```sh
python scripts/configure-lot2-providers.py --output TestResults/Lot2Providers
python scripts/configure-lot2-providers.py --secrets-file /external/runtime-secrets.json --output /external/lot2-provider-configuration --probe
python -m unittest discover -s scripts/tests -v
```

On Windows, use an external Windows path for `--secrets-file` and `--output`. Both Linux CI and Windows CI generate the plan offline and publish it with their existing evidence. Live probes are opt-in and consume four read-only API requests. They do not execute in CI. The generator plans requests; it does not execute the 190 planned daily windows. Acquisition must enforce Twelve Data's configured credit limits, follow Alpaca pagination, retain raw captures with provenance and independently verify completeness before those captures become qualification artifacts.

The generated `qualification-profile.json` replaces the old template scope with the exact ten instruments, calendars and dates. Its `Review` stays null and missing artifact hashes remain missing. Review can be bound to the completed evidence package later; generating configuration or passing probes cannot waive a missing artifact.

Recovery budgets: maximum 900 seconds of data loss, maximum 300 seconds for restore plus startup, zero confirmed transactions lost after a crash. Windows Server CI evidence supplements but does not itself qualify the complete corpus on a local Windows PC.

## Documentation references

- https://twelvedata.com/docs
- https://docs.alpaca.markets/us/docs/about-market-data-api
- https://docs.alpaca.markets/us/docs/market-data-faq
- https://www.alphavantage.co/documentation/
- https://fred.stlouisfed.org/docs/api/fred/
