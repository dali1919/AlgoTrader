using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;

namespace AlgoTrader.MarketData;

public static class InstrumentCatalogFactory
{
    public static InstrumentCatalogSnapshot Create(IReadOnlyList<MarketDataAsset> assets, DateOnly validFrom)
    {
        var definitions = assets.Select(asset => asset.Instrument ?? new InstrumentDefinition(
            "legacy:" + asset.Id, asset.Id, asset.Name, asset.Currency, "Unspecified", "UTC",
            asset.AssetClass, asset.TradingCalendarId)).ToArray();
        var instruments = definitions.GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase).Select(group =>
        {
            if (group.Distinct().Count() != 1)
            {
                throw new ArgumentException("Conflicting definitions for a stable instrument ID.");
            }

            return group.First();
        }).ToArray();
        var mappings = new List<ProviderInstrumentMapping>();
        var bindings = new List<ResearchInstrumentBinding>();
        var memberships = new List<UniverseMembership>();
        for (var index = 0; index < assets.Count; index++)
        {
            var asset = assets[index];
            var from = asset.CatalogValidFrom ?? validFrom;
            var to = asset.CatalogValidTo;
            mappings.AddRange(asset.EffectiveProviderMappings ?? asset.ProviderSymbols.Select(mapping =>
                new ProviderInstrumentMapping(definitions[index].Id, mapping.Key, mapping.Value, from, to)).ToArray());
            bindings.Add(new(asset.Id, definitions[index].Id, asset.Instrument is null || asset.IsProxy,
                asset.Instrument is null ? "Legacy configuration; identity and proxy relationship are unverified." : asset.ProxyRationale,
                from, to));
            memberships.Add(new("default", asset.Id, from, to));
        }

        var snapshot = new InstrumentCatalogSnapshot("catalog-pending", instruments,
            assets.Select(asset => new ResearchAssetDefinition(asset.Id, asset.Name)).ToArray(),
            mappings.Distinct().ToArray(), bindings.ToArray(), memberships.ToArray());
        var canonical = InstrumentCatalog.Canonicalize(snapshot);
        var hash = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(canonical));
        return canonical with
        {
            Id = "catalog:" + hash
        };
    }
}
