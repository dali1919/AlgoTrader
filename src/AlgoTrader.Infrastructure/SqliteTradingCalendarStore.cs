using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteTradingCalendarStore(string connectionString) : ITradingCalendarStore
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        _ = connectionString;
        throw new NotImplementedException();
    }

    public Task SaveAsync(TradingCalendarSnapshot snapshot, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public Task<TradingCalendarSnapshot?> GetCoveringAsync(string calendarId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
