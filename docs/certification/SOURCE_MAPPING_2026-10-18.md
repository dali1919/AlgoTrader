# Source mapping — Lot 1 closure

This current mapping supersedes the preliminary candidate search. Full specifications and exact file/method/proof links are in LOT1_TRACEABILITY.csv and the canonical requirement JSON. Source hashes and the project graph are retained in evidence/closure/source-inventory.json.

| Campaign | Reviewed source entry points |
| --- | --- |
| A | `src/AlgoTrader.Domain/InstrumentCatalog.cs`; `src/AlgoTrader.Application/InstrumentCatalogFactory.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/InstrumentCatalogSql.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/SqliteInstrumentCatalogStore.cs` |
| B | `src/AlgoTrader.Application/MarketBarInput.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/MarketAdjustedCloseSchema.cs`; `src/AlgoTrader.Research.Runtime/StoredMarketRevisionSelector.cs` |
| C | `src/AlgoTrader.Domain/TradingCalendarIntegrity.cs`; `src/AlgoTrader.MarketData/MarketCoverageEvaluator.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/TradingCalendarSql.cs`; `src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs` |
| D | `src/AlgoTrader.Data.Runtime/FredAlfredMacroDataProvider.cs`; `src/AlgoTrader.Persistence.Macro.Sqlite/SqliteMacroSourceStore.cs`; `src/AlgoTrader.Persistence.Macro.Sqlite/MacroSourceSql.cs`; `src/AlgoTrader.Macro/DeterministicMacroAgent.cs` |
| E | `src/AlgoTrader.Persistence.Sqlite.Common/DocumentProvenanceSql.cs`; `src/AlgoTrader.Persistence.Sqlite.Common/SqliteDocumentProvenanceStore.cs`; `src/AlgoTrader.Persistence.Sqlite.Common/DocumentIngestionSql.cs`; `src/AlgoTrader.Persistence.Research.Sqlite/ResearchArchive.cs` |
| F | `src/AlgoTrader.Research.Runtime/StoredMarketRevisionSelector.cs`; `src/AlgoTrader.Persistence.Macro.Sqlite/SqliteMacroSourceStore.cs`; `src/AlgoTrader.Persistence.Research.Sqlite/ResearchArchive.cs`; `src/AlgoTrader.Domain/TrainingDatasetIntegrity.cs` |
| G | `src/AlgoTrader.MarketData/TwelveDataMarketHistoryProvider.cs`; `src/AlgoTrader.MarketData/AlpacaMarketHistoryProvider.cs`; `src/AlgoTrader.Data.Runtime/FredAlfredMacroDataProvider.cs`; `src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs` |
| H | `src/AlgoTrader.Persistence.Sqlite/SqliteDatabaseIntegrity.cs`; `src/AlgoTrader.Persistence.Sqlite.Common/SqliteDataModelMigration.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/MarketRevisionJournal.cs`; `src/AlgoTrader.Persistence.Sqlite/SqliteSpecialistPersistenceProvider.cs` |
| I | `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/MarketRevisionJournal.cs`; `src/AlgoTrader.Persistence.Sqlite.Common/SqliteDocumentIngestionStore.cs` |
| J | `src/AlgoTrader.Data.Endpoints/Controllers/MarketDataController.cs`; `src/AlgoTrader.Data.Endpoints/Controllers/DocumentIngestionController.cs`; `src/AlgoTrader.Hosting/ApiRequestAuthorization.cs` |
| K | `src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs`; `src/AlgoTrader.Persistence.Macro.Sqlite/SqliteMacroSourceStore.cs` |
| L | `src/AlgoTrader.Persistence.Sqlite.Common/SqliteSnapshotPersistence.cs`; `src/AlgoTrader.Persistence.Historical.Sqlite/SqliteTrainingDatasetStore.cs`; `src/AlgoTrader.Domain/TrainingDatasetIntegrity.cs`; `src/AlgoTrader.Research.Runtime/DiscoveryOrchestrator.cs` |
| M | `src/AlgoTrader.Hosting/ApiRequestAuthorization.cs`; `src/AlgoTrader.Persistence.Sqlite/SpecialistDatabaseOptions.cs`; `src/AlgoTrader.Persistence.Sqlite/SqliteSpecialistPersistenceProvider.cs` |
| N | `src/AlgoTrader.Domain/TrainingDatasetIntegrity.cs`; `src/AlgoTrader.Persistence.Historical.Sqlite/SqliteTrainingDatasetStore.cs`; `src/AlgoTrader.Research.Runtime/DiscoveryOrchestrator.cs` |
