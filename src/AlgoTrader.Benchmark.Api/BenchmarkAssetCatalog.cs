using AlgoTrader.MarketData;

namespace AlgoTrader.Benchmark.Api;

public sealed class BenchmarkAssetCatalog
{
    private readonly IReadOnlyDictionary<string, MarketDataAsset> _assets;

    public BenchmarkAssetCatalog(IEnumerable<MarketDataAssetConfiguration> assets)
    {
        var configured = assets.Select(asset => asset.ToMarketDataAsset()).ToArray();
        if (configured.Any(asset => string.IsNullOrWhiteSpace(asset.Id)
            || asset.ProviderSymbols.Count == 0)
            || configured.Select(asset => asset.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != configured.Length)
        {
            throw new InvalidOperationException("Benchmark assets require unique IDs and provider symbol mappings.");
        }

        _assets = configured.ToDictionary(asset => asset.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<MarketDataAsset> All => _assets.Values.ToArray();

    public MarketDataAsset GetRequired(string assetId)
    {
        return _assets.TryGetValue(assetId, out var asset)
            ? asset
            : throw new KeyNotFoundException($"Unknown asset '{assetId}'. Use a configured DataHub:Assets ID.");
    }
}
