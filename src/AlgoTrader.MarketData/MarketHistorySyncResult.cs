namespace AlgoTrader.MarketData;

public sealed record MarketHistorySyncResult(
    int ProcessedBars,
    int NewlyAddedRows,
    int NewlyAddedHistoricalRows,
    string[] ProvidersUsed,
    string[] Errors,
    MarketAssetCoverage[]? Coverage = null);
