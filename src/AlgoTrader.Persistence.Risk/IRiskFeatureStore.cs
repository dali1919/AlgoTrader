namespace AlgoTrader.Persistence.Risk;

public interface IRiskFeatureStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(string id, string snapshotId, string json, CancellationToken cancellationToken);
    Task<string?> ReadAsync(string id, CancellationToken cancellationToken);
}
