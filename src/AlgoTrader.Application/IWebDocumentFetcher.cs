using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public interface IWebDocumentFetcher
{
    Task<string?> FetchTextAsync(string url, CancellationToken cancellationToken);
}
