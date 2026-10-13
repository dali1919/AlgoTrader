# Clean Architecture

## Dependency direction

- `AlgoTrader.Domain` contains business concepts and has no project dependencies.
- `AlgoTrader.Application` contains use cases, policies, and ports. It may depend on Domain and pure processing libraries.
- `AlgoTrader.Infrastructure` implements persistence and external-system adapters. It depends inward on Application and Domain.
- `AlgoTrader.Host` is the API/composition root. Controllers translate HTTP requests and responses; dependency registration wires Application ports to Infrastructure adapters.
- Quant, Trading, Prediction, Historical Intelligence, and Market Data remain focused libraries. They do not own web or persistence concerns.

## Shared processing code

`AlgoTrader.DocumentProcessing` contains deterministic, side-effect-free helpers for HTML-to-text extraction and content fingerprints. It has no infrastructure dependency, so the same behavior is reusable and unit-testable.

Test support lives under `tests/Shared`. Unit tests and architecture checks live under `tests/Unit`; tests that exercise full workflows and database I/O live under `tests/Integration`. Integration databases are unique disposable SQLite files outside the repository and are never shared with application data.

## Historical storage

Historical use cases depend on the `IHistoricalStore` port in
`AlgoTrader.HistoricalIntelligence`. The SQLite implementation lives in
`AlgoTrader.Infrastructure`; the port is owned by `AlgoTrader.Application` and keeps its schema and statements in
`SqliteHistoricalStatements`. Select the registered adapter with
`HistoricalStorage:Provider` (currently `Sqlite`). Adding another database
requires an infrastructure adapter that implements `IHistoricalStore` and a
provider registration; historical controllers and market data workflows remain
unchanged.
