namespace AlgoTrader.Domain;

public sealed record NativeMarketObservation(string VersionId, string Symbol, string Provider, DateTimeOffset AvailableAtUtc,
    DateTimeOffset RecordedAtUtc, double Open, double High, double Low, double Close, double Volume,
    string? InstrumentId, string? CatalogVersionId, string BarSize, string Adjustment, string ContentHash, string? SourceProviderSymbol = null);
