namespace AlgoTrader.Domain;

public sealed record InstrumentDefinition(string Id, string Symbol, string Name, string Currency,
    string Exchange, string TimeZoneId, string AssetClass, string TradingCalendarId);
