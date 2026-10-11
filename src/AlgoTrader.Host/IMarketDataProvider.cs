using AlgoTrader.Infrastructure;

namespace AlgoTrader.HostV6;

public interface IMarketDataProvider : IDataProvider
{
    Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        string assetSymbol,
        string providerSymbol,
        CancellationToken cancellationToken);
}
