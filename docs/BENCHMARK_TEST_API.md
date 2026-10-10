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
| `GET /api/benchmark-test/alpha-vantage/intraday/{assetId}` | Recent intraday bars for one configured asset | `assetId`; optional `interval` (`1min` or `5min`, default `5min`) |

Use ISO dates for unambiguous requests, for example `?from=2026-06-06&to=2026-08-08`. The `dd-MM-yyyy` form is also accepted.

Responses summarize bar counts, coverage dates, and at most two recent daily bars per asset. Alpha Vantage returns at most 20 of the fetched intraday bars. Provider failures return HTTP 502 with the provider error; an Alpha Vantage entitlement error means that the key does not have access to that intraday endpoint.

The benchmark API shares the `DataHub:Assets` list in its own `appsettings.json`. Keep that list aligned with the Host when changing the configurable universe.
