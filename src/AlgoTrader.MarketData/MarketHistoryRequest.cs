namespace AlgoTrader.MarketData;

public sealed record MarketHistoryRequest(
    IReadOnlyList<MarketDataAsset> Assets,
    DateOnly From,
    DateOnly To);
