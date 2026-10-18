using System.Text.Json.Serialization;

namespace AlgoTrader.Domain;

public sealed record TradingCalendarSnapshot(string Id, string CalendarId, string TimeZoneId, string Source,
    DateOnly From, DateOnly To, CalendarDay[] Days,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReferenceSourceVintage[]? ReferenceSources = null);
