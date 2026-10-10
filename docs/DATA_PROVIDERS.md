# Historical Data Providers

## Alpha Vantage market data

The default market provider is Alpha Vantage. `appsettings.json` contains a blank `ALPHAVANTAGE_API_KEY` placeholder. Do not put a real credential in that tracked file. For local JSON configuration, create the Git-ignored `src/AlgoTrader.Host/appsettings.Local.json` file with the same root-level key; otherwise set the `ALPHAVANTAGE_API_KEY` environment variable. Environment variables override JSON settings. Never commit a real key.

The adapter uses `TIME_SERIES_DAILY` with `outputsize=compact`, which returns the latest 100 daily observations on a free key. Alpha Vantage currently documents a standard free allowance of 25 API requests per day; the adapter spaces request starts by at least 15 seconds. The eight-asset default universe therefore uses eight Alpha Vantage requests per full market sync, and repeated manual/automatic syncs can exhaust the daily quota. It imports raw, as-traded OHLCV values. The adapter does not claim dividend- or split-adjusted total-return prices.

| Stable symbol | Research exposure | Alpha Vantage symbol | Interpretation |
| --- | --- | --- | --- |
| `SPX` | S&P 500 | `SPY` | SPDR S&P 500 ETF proxy |
| `NDX` | Nasdaq-100 | `QQQ` | Invesco QQQ ETF proxy |
| `STOXX600` | STOXX Europe 600 | `EXSA.DEX` | Xetra-listed STOXX Europe 600 ETF proxy |
| `NIKKEI225` | Nikkei 225 | `EWJ` | Japan equity ETF proxy |
| `HSI` | Hang Seng Index | `EWH` | Hong Kong equity ETF proxy |
| `UST_SHORT` | U.S. Treasury 1–3 year | `SHY` | Bond ETF |
| `UST_LONG` | U.S. Treasury 20+ year | `TLT` | Bond ETF |
| `GOLD` | Gold | `GLD` | Gold ETF |

The first five instruments are **ETF proxies, not index levels**. They trade in USD, have ETF-specific fees and distributions, and may diverge from their reference indices. Stable internal symbols preserve existing storage and downstream references; use the asset metadata and provider mapping to understand what was actually ingested. The proxy mappings are configurable under `DataHub:Assets`.

Alpha Vantage documents the exact index-data API as Premium. The free daily equity endpoint supports stocks and ETFs, but provides only the latest 100 observations per request. Therefore the default free setup cannot provide decades of history or the exact index series needed for long-horizon retrospective training and backtests. Use a paid index/full-history entitlement or another licensed source for that research requirement. Do not treat the 100-bar feed as a complete historical backtest dataset.

Daily records carry a session date but no precise close-publication timestamp; the adapter assigns 23:00 UTC as a conservative session boundary. Validate regional calendars and timestamps before cross-market event studies. Raw ETF OHLCV should not be treated as a total-return series.

## FRED and ALFRED

Configure macro series under `DataHub:FredSeries`. Set a free FRED API key in the `FRED_API_KEY` environment variable. Credentials belong in environment variables or a secrets manager, never in source-controlled settings. The adapter preserves ALFRED vintage availability; the legacy macro series endpoint should not be used for point-in-time training without vintage handling.

See [Market Data Provider Benchmark](MARKET_DATA_PROVIDER_BENCHMARK.md) for a current comparison of free alternatives.

For example, the local-only JSON file can contain `{ "ALPHAVANTAGE_API_KEY": "your-key" }`.

## Adding another provider

Market and macro providers have separate interfaces: `IMarketDataProvider` and `IMacroDataProvider`. To add a provider:

1. Implement the relevant interface and give it a stable provider `Name`.
2. Register the implementation in dependency injection.
3. Add a `ProviderSymbols` mapping for each asset that provider covers.
4. Set `DataHub:MarketDataProvider` or `DataHub:MacroDataProvider` to that name.
5. Keep stable asset symbols unchanged so stored bars and research references remain consistent.
