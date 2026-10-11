using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public interface IMarketHistoryProvider
{
    string Name
    {
        get;
    }

    Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        MarketHistoryRequest request,
        CancellationToken cancellationToken);
}
