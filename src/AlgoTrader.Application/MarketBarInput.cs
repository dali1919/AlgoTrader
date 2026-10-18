using System.Text.Json.Serialization;

namespace AlgoTrader.Infrastructure;

public sealed record MarketBarInput(
    string Symbol,
    DateTimeOffset TimestampUtc,
    double Open,
    double High,
    double Low,
    double Close,
    double Volume,
    string Provider = "Unknown",
    string? SourceInstrumentId = null,
    string? SourceProviderSymbol = null,
    string? CatalogVersionId = null,
    string Adjustment = "Unspecified",
    string BarSize = "1d",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? AdjustedClose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AdjustedCloseBasis = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AlgoTrader.Domain.MarketAdjustmentVintage? AdjustmentVintage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CloseConvention = null);

