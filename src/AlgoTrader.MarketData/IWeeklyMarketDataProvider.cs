using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public interface IWeeklyMarketDataProvider
{
    string Name
    {
        get;
    }

    Task<IReadOnlyList<MarketBarInput>> GetWeeklyBarsAsync(
        MarketDataAsset asset,
        CancellationToken cancellationToken);
}
