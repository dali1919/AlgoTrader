using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public sealed class DataHubAssetOptions
{
    public string Symbol
    {
        get;
        set;
    } = string.Empty;

    public string Name
    {
        get;
        set;
    } = string.Empty;

    public string Region
    {
        get;
        set;
    } = string.Empty;

    public string Currency
    {
        get;
        set;
    } = string.Empty;

    public string AssetClass
    {
        get;
        set;
    } = string.Empty;

    public string TradingCalendarId
    {
        get;
        set;
    } = "default";

    public DateOnly? HistoryAvailableFrom
    {
        get;
        set;
    }

    public Dictionary<string, string> ProviderSymbols
    {
        get;
        set;
    } = new(StringComparer.OrdinalIgnoreCase);

    public MarketDataAsset ToMarketDataAsset()
    {
        return new MarketDataAsset(
            Symbol,
            Name,
            Currency,
            Region,
            AssetClass,
            ProviderSymbols,
            TradingCalendarId,
            HistoryAvailableFrom);
    }
}
