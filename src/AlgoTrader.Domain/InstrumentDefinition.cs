using System.Text.Json.Serialization;

namespace AlgoTrader.Domain;

public sealed record InstrumentDefinition(string Id, string Symbol, string Name, string Currency,
    string Exchange, string TimeZoneId, string AssetClass, string TradingCalendarId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? TradableFrom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? TradableUntil = null);
