# Benchmark Test API

`AlgoTrader.Benchmark.Api` is a standalone, read-only MVC project for checking provider connectivity and response parsing. It uses the same provider adapters and configured asset mappings as the Host, and does not write to either SQLite database.

## Run

Set provider keys in this project's `appsettings.json` or as environment variables, then run:

```bash
dotnet run --project src/AlgoTrader.Benchmark.Api
```

Open `http://localhost:5081/swagger`. The launch profile binds to localhost. Keep this utility local: each endpoint makes a real provider request and can consume the account's quota.

| Endpoint | What it checks | Parameters |
| --- | --- | --- |
| `GET /api/benchmark-test/twelve-data/history` | Daily history for all configured assets in one or more quota-paced batches | Optional `from` and `to` in `yyyy-MM-dd` (recommended) or `dd-MM-yyyy` format; defaults to 2019-01-01 through yesterday |
| `GET /api/benchmark-test/alpaca/history` | Daily history for all configured assets, including pagination | Optional `from` and `to` in `yyyy-MM-dd` (recommended) or `dd-MM-yyyy` format; defaults to 2019-01-01 through yesterday |
| `GET /api/benchmark-test/alpha-vantage/weekly/{assetId}` | Weekly OHLCV history for one configured asset | `assetId` |

Use ISO dates for unambiguous requests, for example `?from=2026-06-06&to=2026-08-08`. The `dd-MM-yyyy` form is also accepted.

Daily-history responses summarize bar counts and coverage dates with at most two recent bars per asset. Alpha Vantage uses the free `TIME_SERIES_WEEKLY` endpoint, which returns weekly OHLCV for the last trading day of each week; its response includes the latest 20 weekly bars for the selected asset. Provider failures return HTTP 502 with the provider error; an Alpha Vantage provider message is returned as HTTP 502.

The benchmark API shares the `DataHub:Assets` list in its own `appsettings.json`. Keep that list aligned with the Host when changing the configurable universe.

## References

- [Alpha Vantage weekly time series documentation](https://www.alphavantage.co/documentation/#weekly)
