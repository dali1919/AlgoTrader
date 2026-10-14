using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNewsArticleReader : INewsArticleReader
{
    public SqliteNewsArticleReader(string connectionString) { _ = connectionString; }
    public Task<NewsArticleSource?> ReadArticleAsync(string eventVersionId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken) => Task.FromResult<NewsArticleSource?>(null);
}
