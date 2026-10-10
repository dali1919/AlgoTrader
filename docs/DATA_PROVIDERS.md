# Historical Data Providers

## Initial free provider setup

The initial research universe contains five equity indices plus three diversification proxies: two U.S. Treasury bond ETFs and one gold ETF. All assets are configurable under `DataHub:Assets`; each entry has a stable symbol, name, region, currency, asset class, and provider-specific symbol mapping.

| Stable symbol | Index | Region | Currency | Stooq symbol |
| --- | --- | --- | --- | --- |
| `SPX` | S&P 500 | United States | USD | `^spx` |
| `NDX` | Nasdaq-100 | United States | USD | `^ndx` |
| `STOXX600` | STOXX Europe 600 | Europe | EUR | `^sxxp` |
| `NIKKEI225` | Nikkei 225 | Japan | JPY | `^nkx` |
| `HSI` | Hang Seng Index | Hong Kong | HKD | `^hsi` |

Stooq symbol coverage can vary. The synchronization report records a provider error when an instrument is unavailable or returns no valid bars. Confirm the five symbol mappings against Stooq before relying on their history. Provider-specific symbols are configuration values; downstream storage uses the stable symbols in the first column.

The configured bond ETFs (`UST_SHORT`, `UST_LONG`) and gold ETF (`GOLD`) are instrument proxies, not generic bond or commodity spot series. Their Stooq histories must be checked for coverage, distribution treatment, and corporate actions before research use. The current ingestion stores daily OHLCV price bars and does not certify total-return adjustment.

Daily index bars contain price levels. They are not dividend-reinvested total-return series and should not be described as investable portfolio returns. Stooq supplies a session date without a release timestamp; the adapter stores daily bars at a conservative 23:00 UTC timestamp. Validate session-close assumptions before intraday or cross-market studies.

## FRED and ALFRED

Configure the macro series under `DataHub:FredSeries`. The implementation requests FRED/ALFRED observations including real-time periods so it can preserve revisions. Obtain a free FRED API key and set it as the `FRED_API_KEY` process environment variable. Do not commit API keys.

ALFRED vintage dates have day-level rather than intraday precision. The adapter makes each vintage available from 23:59 UTC on the following calendar day. This conservative convention reduces early-use leakage but is not a substitute for original release timestamps.

## Adding another provider

Market and macro providers have separate interfaces: `IMarketDataProvider` and `IMacroDataProvider`. To add a provider:

1. Implement the relevant interface and give it a stable provider `Name`.
2. Register the implementation in dependency injection.
3. Add a `ProviderSymbols` mapping for each asset that provider covers.
4. Set `DataHub:MarketDataProvider` or `DataHub:MacroDataProvider` to that name.
5. Keep stable asset symbols unchanged so stored bars and research references remain consistent.

Provider credentials belong in environment variables or a secrets manager, never in `appsettings.json`.
