namespace AlgoTrader.MarketData;

public class MarketDataAssetConfiguration
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string AssetClass { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public Dictionary<string, string> ProviderSymbols { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public MarketDataAsset ToMarketDataAsset()
    {
        return new MarketDataAsset(Id, Name, Currency, Region, AssetClass, ProviderSymbols);
    }
}
