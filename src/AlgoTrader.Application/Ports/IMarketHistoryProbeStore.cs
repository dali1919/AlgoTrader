using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IMarketHistoryProbeStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<MarketHistoryProbe[]> ReadAsync(string sourceKey, CancellationToken cancellationToken);
    Task SaveAsync(MarketHistoryProbe probe, CancellationToken cancellationToken);
    Task ClearAsync(CancellationToken cancellationToken);
}
