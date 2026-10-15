using AlgoTrader.MarketData;

namespace AlgoTrader.Application.Ports;

public interface IMarketBarRejectionStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(MarketBarRejection rejection, CancellationToken cancellationToken);
}
