using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public interface IMarketHistoryProvider
{
    string Name
    {
        get;
    }

    // Adapter request policy, independent from instrument inception and data availability.
    DateOnly? EarliestRequestDate => null;

    Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        MarketHistoryRequest request,
        CancellationToken cancellationToken);
}
