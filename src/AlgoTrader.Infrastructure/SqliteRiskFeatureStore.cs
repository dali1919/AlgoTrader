namespace AlgoTrader.Infrastructure;

public sealed class SqliteRiskFeatureStore(string connectionString)
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return Task.CompletedTask;
    }
    public Task SaveAsync(string id, string snapshotId, string json, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<string?> ReadAsync(string id, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}
