using AlgoTrader.Domain;

namespace AlgoTrader.MarketData;

public static class HistoricalMarketAssetResolver
{
    public static MarketDataAsset Resolve(InstrumentCatalogSnapshot catalog, string assetId, DateOnly from, DateOnly to)
    {
        InstrumentCatalog.Validate(catalog);
        var definition = catalog.ResearchAssets.SingleOrDefault(item => Equal(item.Id, assetId));
        if (definition is null || !catalog.Memberships.Any(item => Equal(item.ResearchAssetId, assetId)
            && Equal(item.UniverseId, "default") && item.ValidFrom <= to && (item.ValidTo is null || item.ValidTo > from)))
        {
            throw new ArgumentException("Research asset is not in the dated historical universe.");
        }
        var bindings = catalog.Bindings.Where(item => Equal(item.ResearchAssetId, assetId) && item.ValidFrom <= to
            && (item.ValidTo is null || item.ValidTo > from)).OrderBy(item => item.ValidFrom).ToArray();
        var instruments = catalog.Instruments.Where(item => bindings.Any(binding => Equal(binding.InstrumentId, item.Id))).ToArray();
        if (instruments.Length == 0 || instruments.Select(item => (item.Currency, item.TradingCalendarId)).Distinct().Count() != 1)
        {
            throw new InvalidDataException("Historical research requires instrument bindings with a consistent currency/calendar; explicit conversion is required otherwise.");
        }
        var first = instruments[0];
        var mappings = catalog.ProviderMappings.Where(item => instruments.Any(instrument => Equal(instrument.Id, item.InstrumentId))
            && item.ValidFrom <= to && (item.ValidTo is null || item.ValidTo > from)).OrderBy(item => item.ValidFrom).ToArray();
        if (mappings.Length == 0)
        {
            throw new InvalidDataException("Historical research requires dated provider mappings.");
        }
        return new(definition.Id, definition.Name, first.Currency, "HistoricalCatalog", first.AssetClass,
            mappings.GroupBy(item => item.Provider, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().ProviderSymbol, StringComparer.OrdinalIgnoreCase),
            first.TradingCalendarId, Instrument: first, EffectiveProviderMappings: mappings);
    }

    private static bool Equal(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
