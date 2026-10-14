using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNewsSourceStore : INewsEventReader
{
    public SqliteNewsSourceStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    }

    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SaveGdeltAsync(string rawLine, string captureId, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<NativeNewsEvent[]> ReadEventsAsync(DateTimeOffset asOfUtc, string temporalMode, int limit, CancellationToken cancellationToken) => Task.FromResult(Array.Empty<NativeNewsEvent>());
}
