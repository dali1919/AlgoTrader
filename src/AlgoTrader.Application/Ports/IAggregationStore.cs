using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IAggregationStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(StoredAggregation aggregation, CancellationToken cancellationToken);
    Task<StoredAggregation?> ReadAsync(string requestKey, CancellationToken cancellationToken);
}
