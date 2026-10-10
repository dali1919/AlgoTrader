using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public interface IIntradayMarketDataProvider
{
    string Name
    {
        get;
    }

    Task<IReadOnlyList<MarketBarInput>> GetLatestIntradayBarsAsync(
        MarketDataAsset asset,
        string interval,
        CancellationToken cancellationToken);
}
