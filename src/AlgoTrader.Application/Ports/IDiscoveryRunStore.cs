namespace AlgoTrader.Application.Ports;

public interface IDiscoveryRunStore
{
    Task SaveAsync(string id, DateTimeOffset cutoff, string reportJson, CancellationToken cancellationToken);
    Task<string?> ReadAsync(string id, CancellationToken cancellationToken);
}
