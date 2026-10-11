# AlgoTrader Host MVC structure

`AlgoTrader.Host` uses ASP.NET Core MVC controllers for its HTTP APIs. `Program.cs` is the composition root: it registers application services, adapters, repositories, and controller dependencies, then maps controllers.

## Feature controllers

| Controller | Routes |
| --- | --- |
| `QuantController` | `/api/quant/*` |
| `BacktestsController`, `PortfolioBacktestsController`, `StrategiesController` | Backtests, portfolio research, and strategy evaluation |
| `MarketDataController`, `PredictionsController` | Provider synchronization, market bars, news candidates, event-impact predictions |
| `HistoricalController`, `ArchiveController`, `DiscoveryController` | Historical events and bars, document archives, discovery |
| `AiModelsController` | Training rows, model training, forecasts, model retrieval |
| `StrategyConfigurationsController`, `StrategyStateController` | Strategy settings and state |
| `OrdersController` | Order intents and recent orders |
| `ResearchController`, `MonitoringController`, `SystemController`, `MacroController` | Research, monitoring, system information, macro vintages |

Each controller is in its own file. Controllers depend on the existing application services and persistence abstractions through constructor injection. SQL-backed news candidate reads are kept in `NewsCandidateStore`.

## Authentication and public probes

The existing middleware continues to require `X-Admin-Token` on every `/api/*` route. The `/health`, `/health/live`, and `/health/ready` probes remain public. MVC actions preserve their existing paths and response shapes, including not-found and validation responses. Swagger discovers the controller routes through MVC API Explorer.

Run the Host startup regression and integration test suite after changes to controller mapping or dependency registration.
