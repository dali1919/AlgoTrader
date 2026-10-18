using System.Text.Json.Serialization;

namespace AlgoTrader.Domain;

public sealed record NativeMarketObservation(string VersionId, string Symbol, string Provider, DateTimeOffset AvailableAtUtc,
    DateTimeOffset RecordedAtUtc, double Open, double High, double Low, double Close, double Volume,
    string? InstrumentId, string? CatalogVersionId, string BarSize, string Adjustment, string ContentHash, string? SourceProviderSymbol = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? AdjustedClose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdjustedCloseBasis = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AlgoTrader.Domain.MarketAdjustmentVintage? AdjustmentVintage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CloseConvention = null);
