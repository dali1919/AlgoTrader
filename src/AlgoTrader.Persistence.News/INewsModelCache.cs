namespace AlgoTrader.Persistence.News;

public interface INewsModelCache
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<bool> TryClaimAsync(string key, CancellationToken cancellationToken);
    Task<string?> ReadAsync(string key, CancellationToken cancellationToken);
    Task CompleteAsync(string key, string json, CancellationToken cancellationToken);
    Task FailAsync(string key, string reason, CancellationToken cancellationToken);
}
