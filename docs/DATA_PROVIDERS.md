# Historical Data Providers

## Provider routing

| Provider | Use in AlgoTrader | Quota strategy |
| --- | --- | --- |
| Twelve Data Basic | Primary daily OHLCV history from `DataHub:InitialHistoryStart` (2015-01-01 by default) | Batches up to 8 symbols in one request; reserves the Basic plan's 8 credits/minute. Credits are still charged per symbol. |
| Alpaca Basic | Fallback and repair for assets still missing after Twelve Data | Requests only uncovered symbols, batches up to 20, follows `next_page_token`, and explicitly requests the IEX feed. |
| Alpha Vantage | Weekly OHLCV checks in Benchmark Test | Calls the free `TIME_SERIES_WEEKLY` endpoint for one configured asset; returns weekly bars without requesting premium intraday data. |

The local SQLite databases are the cache and the backtest read source. The synchronizer checks each asset's first and last stored dates before calling a vendor. A complete, recent series is skipped; a refresh overlaps a few calendar days and uses idempotent upserts. Concurrent sync requests are gated to avoid duplicate quota use. The first import starts at the configured historical start date.

Adjusted prices are requested from Twelve Data and Alpaca so fallback bars use the same adjustment intent. Vendors may revise adjusted history after corporate actions. For point-in-time research, preserve raw prices and dated corporate-action data or save provider vintages; one current adjusted download is not a full point-in-time dataset.

## Configured free-tier test universe

| Stable ID | Provider ticker | Exposure |
| --- | --- | --- |
| `SPX` | `SPY` | U.S. large-cap equities |
| `NDX` | `QQQ` | U.S. technology-heavy equities |
| `STOXX600` | `VGK` | Europe equities |
| `NIKKEI225` | `EWJ` | Japan equities |
| `HSI` | `EWH` | Hong Kong equities |
| `UST_SHORT` | `SHY` | Short U.S. Treasuries |
| `UST_LONG` | `TLT` | Long U.S. Treasuries |
| `GOLD` | `GLD` | Gold |

These are U.S.-listed ETF proxies selected for common provider coverage, not cash index, direct bond, or spot-gold series. They have ETF-specific fees, distributions, and tracking differences. Provider access still depends on each account's entitlement.

## Credentials

Set the values directly in the `appsettings.json` for the project you run. The Host reads `src/AlgoTrader.Host/appsettings.json`; Benchmark Test reads `src/AlgoTrader.Benchmark.Api/appsettings.json`. Both files expose the provider credential fields below. Environment variables with the same names override JSON values.

| Configuration key | Provider or purpose |
| --- | --- |
| `TWELVEDATA_API_KEY` | Twelve Data daily history |
| `ALPACA_API_KEY_ID`, `ALPACA_API_SECRET_KEY` | Alpaca daily-history fallback |
| `ALPHAVANTAGE_API_KEY` | Alpha Vantage weekly data in Benchmark Test |
| `FRED_API_KEY` | FRED macro series |
| `BRAVE_API_KEY` | Brave Search, when `Research:SearchProvider` is `brave` |
| `OPENAI_API_KEY` | OpenAI document extraction |
| `ALGOTRADER_ADMIN_TOKEN` | Host API access via `X-Admin-Token` |

The Alpaca error `credentials are not configured` means one or both Alpaca values are blank in the effective configuration. Restart the project after editing `appsettings.json`.

## Initial local import

Run the Host API and call the protected endpoint once:

```http
POST /api/data/market/bootstrap
X-Admin-Token: <ALGOTRADER_ADMIN_TOKEN>
```

Set `ALGOTRADER_ADMIN_TOKEN` in the Host process. The endpoint is safe to repeat: it checks stored coverage and upserts bars. `POST /api/data/sync` also runs the market, macro, and news synchronization.

## Standalone provider checks

Run `src/AlgoTrader.Benchmark.Api` and open `http://localhost:5081/swagger`. It exposes one MVC controller per provider:

- Twelve Data and Alpaca: daily history for the configured universe; optional `from` and `to` dates.
- Alpha Vantage: weekly OHLCV history for one asset; the API returns its weekly series and the Benchmark response shows the latest 20 bars.

These calls contact the actual provider and consume quota. Keep the benchmark API local.

## References

- [Twelve Data Basic pricing and credits](https://twelvedata.com/pricing)
- [Twelve Data historical ranges and output limits](https://support.twelvedata.com/en/articles/5214728-getting-historical-data)
- [Alpaca multi-symbol historical bars](https://docs.alpaca.markets/us/reference/stockbars)
- [Alpaca market-data plan and feed limits](https://docs.alpaca.markets/us/docs/about-market-data-api)
