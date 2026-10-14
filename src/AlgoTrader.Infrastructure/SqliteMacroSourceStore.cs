using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteMacroSourceStore : IMacroVintageReader
{
    public SqliteMacroSourceStore(string connectionString, TimeProvider? clock = null) { _ = connectionString; _ = clock; }
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SaveAsync(string series, DateOnly date, double value, DateTimeOffset availableAt, string source, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<NativeMacroVintage[]> ReadVintagesAsync(string series, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken) => Task.FromResult(Array.Empty<NativeMacroVintage>());
}
