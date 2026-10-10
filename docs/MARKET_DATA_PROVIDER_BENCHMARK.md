# Free Market Data Provider Benchmark

**Reviewed: 2026-10-10.** This comparison focuses on the current AlgoTrader use case: configurable daily history, a 20-asset ceiling, U.S. and international market exposure, and exploratory 1–5 minute data without a subscription.

## Comparison

| Provider / free tier | Limits and history | Coverage and caveats | Assessment for AlgoTrader |
| --- | --- | --- | --- |
| **Alpaca Basic** | Historical stock bars available since 2016; the plan lists 200 historical API calls/minute. Historical bars can be requested for multiple symbols in one call. | US stocks and ETFs only. Free live data is IEX-only, so its live bars and volume are not consolidated across US exchanges. The market-data FAQ documents historical SIP requests when the query end is at least 15 minutes old. | **Strongest alternative for a US-listed ETF proxy universe** and 1–5 minute experiments. It cannot supply the exact European or Asian index series. Validate the historical feed and account access before replacing Alpha Vantage. |
| **Twelve Data Basic** | 8 API credits/minute and 800/day. A time-series request costs one credit per symbol; batch calls still charge each symbol. Daily series can return up to 5,000 points and are documented back to the first trading date for most symbols. | Basic provides US equities/ETFs, forex, crypto, and limited global trial symbols. Broader international market access is tiered. US EOD bars become available after midnight Eastern on the next trading day. | **Best capacity for free EOD prototyping** if the assets are covered by the Basic entitlement. A 20-symbol sync costs 20 credits, despite being batchable. Check each symbol's entitlement first. |
| **Alpha Vantage** | Free allowance is 25 API requests/day. `TIME_SERIES_DAILY` compact returns the latest 100 points; full history is Premium. | Exact index data through `INDEX_DATA` is Premium. Daily standard endpoint is for equities/ETFs. | Useful for a small daily sample, but the free history is too short for the planned retrospective learning and walk-forward tests. |
| **Marketstack Free** | 100 requests/month and up to 12 months of EOD history. | EOD-focused; intraday is paid. | A full sync of 20 assets would use 20 requests, so the monthly quota supports only five full-universe syncs. The 12-month history is too short for the intended backtests. |
| **Stooq** | Public CSV endpoint was used previously. | In this project the endpoint returned non-CSV/unsupported-symbol errors for every configured instrument. | Do not rely on it until its access issue is resolved and the endpoint is independently verified. |

## Recommendation

For a no-cost evaluation, **test Alpaca Basic first** if the immediate goal is daily or 1–5 minute data for US-listed ETFs representing the selected markets. Its multi-symbol history API and history since 2016 are more useful for this work than Alpha Vantage's 100-point compact series. Keep the feed semantics visible: live Basic is IEX, not consolidated US market data.

Twelve Data is a reasonable second candidate when request capacity is the main constraint. Its Basic tier is generous in daily credits and the time-series endpoint supports longer daily histories, but free access to non-US listings is limited to trial symbols. Confirm the chosen symbols in an actual Basic account before building the adapter.

Neither candidate should be treated as a free source of the exact S&P 500, Nasdaq-100, STOXX Europe 600, Nikkei 225, and Hang Seng index histories. The current Alpha Vantage configuration uses ETF proxies; those are distinct instruments with their own price, currency, expenses, distributions, and trading hours. Keep proxy metadata and currency conversion explicit. Do not call proxy returns index returns.

This is a provider shortlist, not a market-data quality certification. Before using any feed for model evaluation, verify symbol coverage, adjusted-price semantics, missing sessions, timezone boundaries, licensing, point-in-time availability, and corporate actions. Do not mix unadjusted closes with total-return or index-level labels.

## Official references

- Alpha Vantage daily API and output-size rules: <https://www.alphavantage.co/documentation/>
- Alpha Vantage free request allowance: <https://www.alphavantage.co/support/api-key/>
- Alpaca market-data plan coverage and historical range: <https://docs.alpaca.markets/us/docs/about-market-data-api>
- Alpaca IEX/SIP feed behavior: <https://docs.alpaca.markets/us/docs/market-data-faq>
- Alpaca multi-symbol historical bars: <https://docs.alpaca.markets/us/reference/stockbars>
- Twelve Data Basic plan and credits: <https://twelvedata.com/pricing>
- Twelve Data historical-series depth and 5,000-point cap: <https://support.twelvedata.com/en/articles/5656039-how-to-get-historical-prices>
- Twelve Data batch-credit behavior: <https://support.twelvedata.com/en/articles/5203360-batch-api-requests>
- Twelve Data US equity/EOD availability: <https://support.twelvedata.com/en/articles/9935903-us-equities-market-data>
- Marketstack free-tier limits: <https://marketstack.com/pricing>
