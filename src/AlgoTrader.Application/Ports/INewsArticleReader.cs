using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface INewsArticleReader
{
    Task<NewsArticleSource?> ReadArticleAsync(string eventVersionId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken);
}
