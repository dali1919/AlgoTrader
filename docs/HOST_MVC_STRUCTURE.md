# Business APIs and MVC composition

> Validation: the [accepted Lot 2 Windows reference deployment](certification/README.md) starts/restarts the four real business APIs and performs authenticated native reads after restoration. This qualifies the declared deployment and market corpus; the reference nonmarket stores start empty.

The former Host was split in PR #20. Program.cs in each executable is a thin entry point. AlgoTrader.Hosting owns common startup/DI, logging, authentication, initialization and health. Controllers live in separate endpoint libraries.

| Executable / endpoint library | Controllers and ownership |
| --- | --- |
| Data.Api / Data.Endpoints | Archive, Fed, Macro, MarketData, Sources, DocumentIngestion, DocumentContent, DocumentManifest, Calendars |
| Analysis.Api / Analysis.Endpoints | MacroEquityAnalysis, NewsAgent, RiskAgent, AgentModules |
| Research.Api / Research.Endpoints | Quant, Backtests, PortfolioBacktests, Historical, Discovery, Predictions, AiModels, TrainingDatasets, EventEvidenceValidations, Research |
| Trading.Api / Trading.Endpoints | Orders, Strategies, StrategyConfigurations, StrategyState |
| Hosting shared operational surface | Home, System, Monitoring and public health |
| Compatibility Host | all endpoint libraries |

BusinessApplicationCatalog explicitly selects MVC application parts. Transitive service dependencies do not expose peer business routes. Existing URL paths and response shapes are preserved on the owning API and Composite Host. New routes must be added to the correct endpoint library and its isolation tests.

The four applications have launch ports 5190–5193 (Data, Analysis, Research, Trading). Environment URL overrides and then command-line arguments override shared JSON defaults. Published applications include the shared appsettings file; settings are loaded from the executable directory.

Workers: DataHubWorker only in Data; ResearchWorker only in Research; OutboxDispatcher only in Trading; none in Analysis. Composite keeps the original workers. Existing Enabled flags still govern whether work executes.

Every business /api route requires X-Admin-Token matching ALGOTRADER_ADMIN_TOKEN. Health probes remain public. Swagger is enabled in Development. Benchmark.Api is separate and does not inherit this shared token middleware.

Shared composition still initializes all stores and registers common dependencies in every API; there is no gateway or cross-process scheduler. See [audit A03–A05](ARCHITECTURE_AUDIT_2026-10-14.md) and [operations](OPERATIONS.md).
