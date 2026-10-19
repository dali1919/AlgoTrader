# Market data providers

## Lot 2 qualification versus normal ingestion

The default eight ETF proxies and 2015 history start are configuration defaults, not the certified basket. The accepted Lot 2 scope is ten instruments (adding AAPL and XOM), 2016-01-01 through 2026-10-16, daily USD, current-vintage HistoricalReconstruction. Its explicit collector requests raw conventions; its reviewed price rule selects Twelve Data only after retained Yahoo corroboration and split-basis normalization. Alpaca consolidated close remains a separate diagnostic. Normal fallback ingestion does not automatically apply that certificate to new rows, assets or dates.

Provider adjustment/feed settings are explicit and may differ between the normal workflow and certification. An adjusted value or matching adjustment intent does not prove equivalent close definitions, reinvestment economics or historical factor availability. See [qualification status](certification/README.md) and [the reference rule](certification/LOT2_YAHOO_REFERENCE_QUALIFICATION.md). Account entitlements and quotas must be checked with the provider; the campaign does not promise future free access.


## Provider roles

| Provider | Role | Request strategy |
| --- | --- | --- |
| Twelve Data Basic | Daily history from `DataHub:InitialHistoryStart` (2015-01-01 by default) | Sends configured symbols together, up to eight symbols per request, and enforces at most eight symbol credits in a rolling minute. |
| Alpaca Basic | Fallback and repair for symbols still missing after Twelve Data | Requests only the uncovered symbols together, follows `next_page_token`, and uses the Basic `iex` feed. Each page logs Alpaca's `X-Request-ID` for support diagnostics. |
| Alpha Vantage | Weekly OHLCV checks through Benchmark Test | Uses the free `TIME_SERIES_WEEKLY` endpoint for one configured asset. The endpoint returns weekly open, high, low, close, and volume; it is not part of the daily backfill pipeline. |

Daily market bar rows include a `Provider` source column in both `MarketBars` and `historical_bars`. Existing rows receive `Unknown` during the schema upgrade; newly imported rows record `TwelveData` or `Alpaca`.

The local database is the cache and the backtest read source. Before calling a provider, bootstrap checks first/latest dates and compares observed sessions among assets that share a configured `TradingCalendarId`. Gaps are fetched starting at the earliest missing session; stale histories are refreshed with a five-day overlap. Existing rows are left untouched and only missing keys are inserted. This peer-calendar check can detect an isolated missing bar, but it cannot prove a session is missing when every peer is missing the same date; a single-asset calendar is explicitly marked unverifiable. The response distinguishes `processedBars` from `newlyAddedRows` in `MarketBars` and `newlyAddedHistoricalRows` in `historical_bars`; repeating a current bootstrap returns zero new rows. Provider symbol mappings and the asset universe are configured under `DataHub:Assets`.

Daily requests ask both providers for split and dividend adjusted bars to keep the series consistent when Alpaca fills gaps. Twelve Data historical requests set both `start_date` and `end_date` and omit `outputsize`, so the provider returns the full bounded range; each request supports at most 5,000 points. The configured 2015-onward daily series remains below this ceiling. These vendor adjusted histories are revised retrospectively when corporate actions are applied. For strict point-in-time research, retain raw prices and dated corporate-action records or archive each provider response vintage; a current adjusted download alone is not a complete point-in-time dataset.

Batching reduces HTTP request count. Twelve Data still accounts credits per requested symbol, so expanding the universe increases quota use even when several symbols share a request. The request gate reserves one credit per symbol against the Basic plan's documented eight-credits-per-minute limit; smaller batches can share that minute. Basic also has a documented 800-credit daily cap. The adapter records Twelve Data's `api-credits-used` and `api-credits-left` response headers in structured logs so operators can monitor quota consumption. The provider may still restrict account data entitlements.

The official [Alpha Vantage weekly API](https://www.alphavantage.co/documentation/#weekly) reports one bar for the last trading day of each week. Benchmark Test displays the latest 20 weekly bars.

## Configure credentials

Set these environment variables in the launch profile or shell. Do not commit keys:

| Environment variable | Used by |
| --- | --- |
| `TWELVEDATA_API_KEY` | Historical primary |
| `ALPACA_API_KEY_ID` and `ALPACA_API_SECRET_KEY` | Historical fallback |
| `ALPHAVANTAGE_API_KEY` | Weekly Benchmark endpoint |

The tracked `appsettings.json` files keep empty placeholders. Environment variables override those values.

## Initial local load

Run the Host API, then call the protected endpoint once:

```http
POST /api/data/market/bootstrap
X-Admin-Token: <ALGOTRADER_ADMIN_TOKEN>
```

This imports daily market history only. `ALGOTRADER_ADMIN_TOKEN` must be set in the Host process. The endpoint is safe to repeat: it checks stored date coverage and freshness before provider calls, inserts only missing rows, and reports the actual new row counts.

To delete every imported daily market bar from both market-data stores, call the protected endpoint:

```http
DELETE /api/data/market/history
X-Admin-Token: <ALGOTRADER_ADMIN_TOKEN>
```

It returns the deleted row count from `MarketBars` and `historical_bars`. The endpoint runs `DELETE FROM MarketBars;` and `DELETE FROM historical_bars;` against their respective SQLite connections. It keeps the tables, indexes, and unrelated data intact. Run bootstrap again to reimport history. `POST /api/data/sync` additionally runs the existing macro and news synchronization.

Canonical market writes and native Risk reads use the selected Risk store; legacy market versions are transferred additively from the industrial store with retained proofs. Platform/industrial data still have separate duties. Check `GET /api/market/bars/{symbol}` after bootstrap. Configured IDs such as `SPX` are distinct from provider tickers such as `SPY`; inspect the effective `DataHub:Assets` and dated instrument catalog.

## Default free-tier test universe

The default configuration uses U.S.-listed ETF proxies so the free U.S. equity feeds can cover equities, non-U.S. regions, U.S. Treasuries, and gold:

| Local ID | ETF | Exposure |
| --- | --- | --- |
| `SPX` | SPY | U.S. large-cap equities |
| `NDX` | QQQ | U.S. technology-heavy equities |
| `STOXX600` | VGK | Europe equities |
| `NIKKEI225` | EWJ | Japan equities |
| `HSI` | EWH | Hong Kong equities |
| `UST_SHORT` | SHY | Short U.S. Treasuries |
| `UST_LONG` | TLT | Long U.S. Treasuries |
| `GOLD` | GLD | Gold |

These are ETF proxies, not the cash index or direct bond/gold spot series. Their common U.S. listing also keeps the provider symbol mapping compatible across these plans.

## Provider documentation

- [Twelve Data getting started](https://support.twelvedata.com/en/collections/2999506-getting-started)
- [Twelve Data batched requests](https://support.twelvedata.com/en/articles/5203360-batch-api-requests)
- [Twelve Data historical ranges and 5,000-point limit](https://support.twelvedata.com/en/articles/5214728-getting-historical-data)
- [Twelve Data credits and Basic daily quota](https://support.twelvedata.com/en/articles/5615854-credits)
- [Alpaca market data getting started](https://docs.alpaca.markets/us/docs/getting-started-with-alpaca-market-data)
- [Alpaca historical stock bars API](https://docs.alpaca.markets/us/reference/stockbars)
