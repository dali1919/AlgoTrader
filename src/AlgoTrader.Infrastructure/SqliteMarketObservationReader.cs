using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteMarketObservationReader : IMarketObservationReader
{
    public SqliteMarketObservationReader(string connectionString) { _ = connectionString; }
    public Task<NativeMarketObservation[]> ReadObservationsAsync(string symbol, DateTimeOffset fromUtc, DateTimeOffset asOfUtc,
        string temporalMode, CancellationToken cancellationToken) => Task.FromResult(Array.Empty<NativeMarketObservation>());
}
