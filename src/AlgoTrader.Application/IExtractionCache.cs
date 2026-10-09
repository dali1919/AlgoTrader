namespace AlgoTrader.Application;

public interface IExtractionCache
{
    Task<string?> FindAsync(string cacheKey, CancellationToken cancellationToken);
    Task SaveAsync(string cacheKey, string json, string modelVersion, CancellationToken cancellationToken);
}
