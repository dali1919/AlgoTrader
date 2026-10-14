using AlgoTrader.Domain;
using AlgoTrader.Application.Ports;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteCorporateReportStore : ICorporateReportReader
{
    public SqliteCorporateReportStore(string connectionString, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    }
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SaveAsync(CorporateReportSource source, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<CorporateReportSource[]> ReadReportsAsync(string issuerId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken) =>
        Task.FromResult(Array.Empty<CorporateReportSource>());
}
