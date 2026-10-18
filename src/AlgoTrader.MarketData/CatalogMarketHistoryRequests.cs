using AlgoTrader.Domain;

namespace AlgoTrader.MarketData;

public static class CatalogMarketHistoryRequests
{
    public static IReadOnlyList<MarketHistoryRequest> Create(InstrumentCatalogSnapshot catalog,
        IReadOnlyList<MarketDataAsset> assets, string provider, DateOnly from, DateOnly to)
    {
        if (from > to || to == DateOnly.MaxValue)
        {
            throw new ArgumentException("Invalid catalog history window.");
        }

        InstrumentCatalog.Validate(catalog);
        var endExclusive = to.AddDays(1);
        var boundaries = catalog.ProviderMappings.SelectMany(item => Dates(item.ValidFrom, item.ValidTo))
            .Concat(catalog.Bindings.SelectMany(item => Dates(item.ValidFrom, item.ValidTo)))
            .Concat(catalog.Memberships.SelectMany(item => Dates(item.ValidFrom, item.ValidTo)))
            .Concat(catalog.Instruments.SelectMany(item =>
                new[] { item.TradableFrom, item.TradableUntil }.OfType<DateOnly>()))
            .Append(from).Append(endExclusive).Where(date => date >= from && date <= endExclusive)
            .Distinct().Order().ToArray();
        var requests = new List<MarketHistoryRequest>();
        foreach (var period in boundaries.Zip(boundaries.Skip(1)))
        {
            var resolvedAssets = new List<MarketDataAsset>();
            foreach (var asset in assets)
            {
                if (!catalog.Memberships.Any(item => Equal(item.ResearchAssetId, asset.Id)
                    && Equal(item.UniverseId, "default") && InstrumentCatalog.Includes(item.ValidFrom, item.ValidTo, period.First)))
                {
                    continue;
                }

                var binding = catalog.Bindings.SingleOrDefault(item => Equal(item.ResearchAssetId, asset.Id)
                    && InstrumentCatalog.Includes(item.ValidFrom, item.ValidTo, period.First))
                    ?? throw new InvalidOperationException("A universe member has no instrument binding in the requested period.");
                var instrument = catalog.Instruments.Single(item => Equal(item.Id, binding.InstrumentId));
                if (!InstrumentCatalog.IsTradable(instrument, period.First))
                {
                    continue;
                }
                if (!catalog.ProviderMappings.Any(item => Equal(item.InstrumentId, binding.InstrumentId)
                    && Equal(item.Provider, provider) && InstrumentCatalog.Includes(item.ValidFrom, item.ValidTo, period.First)))
                {
                    continue;
                }

                var resolved = InstrumentCatalog.Resolve(catalog, asset.Id, provider, period.First);
                resolvedAssets.Add(asset with
                {
                    Instrument = resolved.Instrument,
                    IsProxy = resolved.IsProxy,
                    ProxyRationale = resolved.Rationale,
                    Currency = resolved.Instrument.Currency,
                    TradingCalendarId = resolved.Instrument.TradingCalendarId,
                    ProviderSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        [provider] = resolved.ProviderSymbol
                    }
                });
            }

            if (resolvedAssets.Count > 0)
            {
                requests.Add(new(resolvedAssets, period.First, period.Second.AddDays(-1)));
            }
        }

        return requests;
    }

    private static IEnumerable<DateOnly> Dates(DateOnly from, DateOnly? to) =>
        to.HasValue ? new[] { from, to.Value } : new[] { from };

    private static bool Equal(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
