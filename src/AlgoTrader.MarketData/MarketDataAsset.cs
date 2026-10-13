namespace AlgoTrader.MarketData;

public sealed record MarketDataAsset(
    string Id,
    string Name,
    string Currency,
    string Region,
    string AssetClass,
    IReadOnlyDictionary<string, string> ProviderSymbols,
    string TradingCalendarId = "default",
    DateOnly? HistoryAvailableFrom = null);
