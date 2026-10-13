using AlgoTrader.Domain;

namespace AlgoTrader.MarketData;

public static class CatalogMarketHistoryRequests
{
    public static IReadOnlyList<MarketHistoryRequest> Create(InstrumentCatalogSnapshot catalog,
        IReadOnlyList<MarketDataAsset> assets, string provider, DateOnly from, DateOnly to)
    {
        throw new NotImplementedException();
    }
}
