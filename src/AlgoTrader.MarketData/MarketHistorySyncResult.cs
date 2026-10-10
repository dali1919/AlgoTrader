namespace AlgoTrader.MarketData;

public sealed record MarketHistorySyncResult(
    int ProcessedBars,
    string[] ProvidersUsed,
    string[] Errors);
