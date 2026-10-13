namespace AlgoTrader.MarketData;

public sealed record MarketDataAsset(
    string Id,
    string Name,
    string Currency,
    string Region,
    string AssetClass,
    IReadOnlyDictionary<string, string> ProviderSymbols,
    string TradingCalendarId = "default",
    DateOnly? HistoryAvailableFrom = null,
    InstrumentDefinition? Instrument = null,
    bool IsProxy = false,
    string? ProxyRationale = null,
    ProviderInstrumentMapping[]? EffectiveProviderMappings = null,
    DateOnly? CatalogValidFrom = null,
    DateOnly? CatalogValidTo = null);
using AlgoTrader.Domain;

