namespace AlgoTrader.MarketData;

public sealed record MarketHistoryClearResult(
    int MarketBarsDeleted,
    int HistoricalBarsDeleted);
