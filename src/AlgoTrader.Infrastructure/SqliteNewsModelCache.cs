namespace AlgoTrader.Infrastructure;

public sealed class SqliteNewsModelCache(string connectionString)
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return Task.CompletedTask;
    }
    public Task<bool> TryClaimAsync(string key, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<string?> ReadAsync(string key, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    public Task CompleteAsync(string key, string json, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task FailAsync(string key, string reason, CancellationToken cancellationToken) => Task.CompletedTask;
}
